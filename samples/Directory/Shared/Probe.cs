using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using static System.FormattableString;

namespace Shared;

public static class Registration
{
    public static void AddDirectory(this IServiceCollection services, bool useDefaultFreshness)
    {
        if (useDefaultFreshness)
        {
            services.AddBlazorQueries();
        }
        else
        {
            services.AddBlazorQueries(options => options.StaleTime = TimeSpan.FromMinutes(1));
        }

        services.AddScoped<DirectoryPages.UserApi>();
        services.AddProbe();
    }

    public static void AddProbe(this IServiceCollection services)
    {
        services.AddScoped<Probe>();
        services.AddScoped<IQueryTrace>(sp => sp.GetRequiredService<Probe>());
        services.AddScoped<IUserApi>(sp => sp.GetRequiredService<Probe>());
    }
}

internal sealed record UserDto(int Id, string Name, int TeamId);

internal interface IUserApi
{
    Task<UserDto> GetByIdAsync(int id, CancellationToken ct);
}

internal static class UserQueries
{
    public static QueryOptions AlwaysStale { get; } = new() { StaleTime = TimeSpan.Zero };
    public static QueryKey<int, UserDto> ById(int id) => new("probe.by-id", id);
}

internal sealed class Probe : IUserApi, IQueryTrace
{
    internal sealed record Request(int Number, int Id, CancellationToken Token)
    {
        public TaskCompletionSource<UserDto> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public List<Request> Requests { get; } = [];
    public Request? ReleaseOnDisconnect { get; set; }
    public List<string> Events { get; } = [];
    public HashSet<(int Component, QueryTarget Key)> Active { get; } = [];
    public IReadOnlyList<(int Component, int Id)> Observers =>
        Active.Where(x => x.Key is QueryKey<int, UserDto>)
            .Select(x => (x.Component, ((QueryKey<int, UserDto>)x.Key).Argument)).ToArray();
    public event Action? ObserversChanged;
    public event Action? Changed;

    private int _next;
    public int NextComponent() => ++_next;

    private static string Id(QueryTarget key) =>
        key is QueryKey<int, UserDto> user ? user.Argument.ToString(CultureInfo.InvariantCulture) : key.Name;

    public void Rendered(int component, IEnumerable<QueryTarget> keys, int pending) =>
        Log(Invariant($"render {component} [{string.Join(",", keys.Select(Id))}] pending {pending}"));

    public void Acknowledged(int component, IEnumerable<QueryTarget> keys) =>
        Log(Invariant($"ack {component} [{string.Join(",", keys.Select(Id))}]"));

    public void Disposed(int component) => Log(Invariant($"dispose {component}"));

    public void Attach(int component, QueryTarget key)
    {
        if (!Active.Add((component, key)))
        {
            throw new InvalidOperationException("Duplicate observer");
        }

        Log(Invariant($"attach {component} {Id(key)}"));
        ObserversChanged?.Invoke();
    }

    public void Detach(int component, QueryTarget key)
    {
        if (!Active.Remove((component, key)))
        {
            throw new InvalidOperationException("Missing observer");
        }

        Log(Invariant($"detach {component} {Id(key)}"));
        ObserversChanged?.Invoke();
    }

    public void Log(string message)
    {
        Events.Add(message);
        Changed?.Invoke();
    }

    public Task<UserDto> GetByIdAsync(int id, CancellationToken ct)
    {
        var request = new Request(Requests.Count + 1, id, ct);
        Requests.Add(request);
        Log(Invariant($"request {request.Number} for {id}"));
        return request.Reply.Task;
    }

    public void Finish(Request request, bool fail)
    {
        if (ReleaseOnDisconnect == request)
        {
            ReleaseOnDisconnect = null;
        }

        if (fail)
        {
            request.Reply.SetException(new HttpRequestException("Rejected"));
        }
        else
        {
            request.Reply.SetResult(new(request.Id, $"User {request.Id} #{request.Number}", 1));
        }

        Log(Invariant($"{(fail ? "rejected" : "released")} {request.Number}"));
    }
}
