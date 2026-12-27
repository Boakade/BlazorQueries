using System.Net;
using FeralBool.BlazorQuery;

var builder = WebApplication.CreateBuilder();
builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, 0));
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddBlazorQuery(options => options.RetryCount = 0);

await using var app = builder.Build();
var alice = new DelayedProfile("Alice");
var bob = new DelayedProfile("Bob");
var refresh = new DelayedProfile("Bob (updated)");
app.MapGet("/alice", alice.RespondAsync);
app.MapGet("/bob", bob.RespondAsync);
app.MapGet("/bob/refresh", refresh.RespondAsync);
await app.StartAsync();

try
{
    using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
    await using var first = app.Services.CreateAsyncScope();
    await using var second = app.Services.CreateAsyncScope();
    var aliceClient = first.ServiceProvider.GetRequiredService<IQueryClient>();
    var bobClient = second.ServiceProvider.GetRequiredService<IQueryClient>();
    var key = new QueryKey<string>("profile");
    var timeout = TimeSpan.FromSeconds(15);

    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var callers = Enumerable.Range(0, 100).Select(async _ =>
    {
        await start.Task;
        return aliceClient.FetchAsync(key, ct => http.GetStringAsync("/alice", ct));
    }).ToArray();
    start.SetResult();
    var reads = await Task.WhenAll(callers).WaitAsync(timeout);
    var other = bobClient.FetchAsync(key, ct => http.GetStringAsync("/bob", ct));
    await Task.WhenAll(alice.Arrived, bob.Arrived).WaitAsync(timeout);
    Check(reads.All(read => !read.IsCompleted), "A cold read completed before the HTTP reply.");

    bob.Release();
    Check(await other.WaitAsync(timeout) == "Bob", "Bob received another user's profile.");
    Check(!aliceClient.TryGetData(key, out _), "Bob's profile appeared in Alice's cache.");
    alice.Release();
    var results = await Task.WhenAll(reads).WaitAsync(timeout);
    Check(results.All(value => value == "Alice"), "A caller received the wrong profile.");
    Check(alice.Requests == 1, $"Expected one cold request, received {alice.Requests}.");
    Check(bob.Requests == 1 && bobClient.GetData(key) == "Bob", "Bob's cache was not independent.");
    Check(aliceClient.GetData(key) == "Alice", "Alice's cache did not retain her profile.");
    Console.WriteLine($"{results.Length} cold reads received Alice from {alice.Requests} HTTP request.");

    var dispatcher = new ResponseDispatcher();
    var operation = CancellationToken.None;
    Task<string>? body = null;
    var pending = dispatcher.StartAsync(() => bobClient.FetchAsync(key, token =>
    {
        operation = token;
        return body = http.GetStringAsync("/bob/refresh", CancellationToken.None);
    }));
    await refresh.Arrived.WaitAsync(timeout);
    bobClient.Clear();
    try
    {
        await pending.WaitAsync(timeout);
        throw new InvalidOperationException("Clear did not cancel Bob's pending read.");
    }
    catch (OperationCanceledException) when (pending.IsCanceled)
    {
    }

    Check(operation.IsCancellationRequested, "The client did not request service cancellation.");
    Check(!bobClient.TryGetData(key, out _), "Clear retained Bob's profile.");
    refresh.Release();
    var late = await body!.WaitAsync(timeout);
    Check(late == "Bob (updated)" && refresh.Requests == 1, "Unexpected refresh response.");
    await dispatcher.ProcessReplyAsync().WaitAsync(timeout);
    Check(!bobClient.TryGetData(key, out _), "The late reply restored Bob's profile.");
    Check(aliceClient.GetData(key) == "Alice", "Clearing Bob's cache affected Alice.");
    Console.WriteLine("The scopes stayed isolated. Bob's cache stayed empty after the late reply.");
}
finally
{
    alice.Release();
    bob.Release();
    refresh.Release();
    await app.StopAsync();
}

static void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

sealed class DelayedProfile(string name)
{
    private readonly TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _requests;

    public int Requests => Volatile.Read(ref _requests);
    public Task Arrived => _arrived.Task;
    public void Release() => _release.TrySetResult();

    public async Task<string> RespondAsync()
    {
        Interlocked.Increment(ref _requests);
        _arrived.TrySetResult();
        await _release.Task;
        return name;
    }
}

sealed class ResponseDispatcher : SynchronizationContext
{
    private readonly TaskCompletionSource<Action> _reply = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<string> StartAsync(Func<Task<string>> fetch)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try
        {
            return fetch();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    public override void Post(SendOrPostCallback callback, object? state) =>
        _reply.SetResult(() => callback(state));

    public async Task ProcessReplyAsync() => (await _reply.Task)();
}
