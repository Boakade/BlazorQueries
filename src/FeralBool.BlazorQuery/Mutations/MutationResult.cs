namespace FeralBool.BlazorQuery;

/// <summary>Tracks a form or action that submits a write and receives a result.</summary>
public sealed class MutationResult<TInput, TResult>
{
    private readonly QueryClient _client;
    private readonly Func<TInput, CancellationToken, Task<TResult>> _execute;
    private readonly QueryTarget[] _targets;
    private int _pending;
    private Exception? _error;

    internal MutationResult(QueryClient client, Func<TInput, CancellationToken, Task<TResult>> execute,
        QueryTarget[] targets)
    {
        _client = client;
        _execute = execute;
        _targets = targets;
    }

    /// <summary>True during submission and the resulting refreshes.</summary>
    public bool IsPending => Volatile.Read(ref _pending) != 0;

    /// <summary>The last write failure. A new submission clears it.</summary>
    public Exception? Error => Volatile.Read(ref _error);

    /// <summary>Whether the last write failed.</summary>
    public bool IsError => Error != null;

    /// <summary>Submit once and await active refreshes. Returns the service result even if a refresh fails.</summary>
    /// <exception cref="InvalidOperationException">This handle already has a pending submission.</exception>
    public async Task<TResult> ExecuteAsync(TInput input, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _pending, 1) != 0)
        {
            throw new InvalidOperationException("This mutation is already pending.");
        }

        try
        {
            Volatile.Write(ref _error, null);
            cancellationToken.ThrowIfCancellationRequested();
            using var cancellation = _client.BeginWrite(cancellationToken, out var session);
            var token = cancellation.Token;
            _client.CheckWrite(session, token);

            TResult result;
            Task<TResult>? request = null;
            try
            {
                request = _execute(input, token);
                result = await request.WaitAsync(token);
            }
            catch (Exception failure)
            {
                if (token.IsCancellationRequested)
                {
                    if (request != null)
                    {
                        _ = ObserveCompletionAsync(request);
                    }

                    _ = _client.InvalidateTargetsAsync(_targets, session);
                    cancellationToken.ThrowIfCancellationRequested();
                    token.ThrowIfCancellationRequested();
                }
                else
                {
                    _client.CheckWrite(session, CancellationToken.None);
                    Volatile.Write(ref _error, failure);
                }
                throw;
            }

            await _client.InvalidateTargetsAsync(_targets, session).WaitAsync(token);
            _client.CheckWrite(session, token);
            return result;
        }
        finally
        {
            Volatile.Write(ref _pending, 0);
        }
    }

    private static async Task ObserveCompletionAsync(Task request) =>
        await request.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
}

/// <summary>Tracks a form or action that submits a write without a response body.</summary>
public sealed class MutationResult<TInput>
{
    private readonly MutationResult<TInput, bool> _mutation;

    internal MutationResult(QueryClient client, Func<TInput, CancellationToken, Task> execute, QueryTarget[] targets)
    {
        _mutation = new(client, (input, token) => AwaitWriteAsync(execute(input, token)), targets);
    }

    /// <summary>True during submission and the resulting refreshes.</summary>
    public bool IsPending => _mutation.IsPending;

    /// <summary>The last write failure. A new submission clears it.</summary>
    public Exception? Error => _mutation.Error;

    /// <summary>Whether the last write failed.</summary>
    public bool IsError => _mutation.IsError;

    /// <summary>Submit once and await active refreshes. Refresh errors belong to their queries.</summary>
    /// <exception cref="InvalidOperationException">This handle already has a pending submission.</exception>
    public Task ExecuteAsync(TInput input, CancellationToken cancellationToken = default) =>
        _mutation.ExecuteAsync(input, cancellationToken);

    private static async Task<bool> AwaitWriteAsync(Task task)
    {
        await task;
        return true;
    }
}
