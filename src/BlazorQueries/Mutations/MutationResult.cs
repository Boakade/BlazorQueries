namespace BlazorQueries;

/// <summary>Tracks a form or action that submits a write and receives a result.</summary>
public sealed class MutationResult<TInput, TResult>
{
    private readonly QueryClient _client;
    private readonly Func<TInput, CancellationToken, Task<TResult>> _execute;
    private readonly Func<TInput, QueryTarget[]> _selectTargets;
    private readonly Func<TInput, QueryKey<TResult>>? _resultKey;
    private int _pending;
    private Exception? _error;

    internal MutationResult(QueryClient client, Func<TInput, CancellationToken, Task<TResult>> execute,
        Func<TInput, QueryTarget[]> selectTargets, Func<TInput, QueryKey<TResult>>? resultKey = null)
    {
        _client = client;
        _execute = execute;
        _selectTargets = selectTargets;
        _resultKey = resultKey;
    }

    /// <summary>True during submission and the resulting refreshes.</summary>
    public bool IsPending => Volatile.Read(ref _pending) != 0;

    /// <summary>The last write failure. A new submission clears it.</summary>
    public Exception? Error => Volatile.Read(ref _error);

    /// <summary>True for a failed write. A failed query refresh leaves this flag false.</summary>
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
            using var cancellation = _client.BeginWrite(_resultKey != null, out var session, out var order,
                cancellationToken);
            try
            {
                var key = _resultKey?.Invoke(input);
                if (_resultKey != null)
                {
                    ArgumentNullException.ThrowIfNull(key);
                }
                var targets = _selectTargets(input);
                return await SubmitAsync(input, key, targets, order, session, cancellation.Token);
            }
            finally
            {
                if (_resultKey != null)
                {
                    _client.EndResultWrite(order);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            Volatile.Write(ref _pending, 0);
        }
    }

    private async Task<TResult> SubmitAsync(TInput input, QueryKey<TResult>? key, QueryTarget[] targets,
        long order, long session, CancellationToken token)
    {
        _client.SelectWriteKey(key, order, session, token);
        Task<TResult>? request = null;
        TResult result;
        Task refresh;
        try
        {
            try
            {
                request = _execute(input, token);
                result = await request.WaitAsync(token);
            }
            catch (Exception failure)
            {
                _client.CheckWrite(session, token);
                Volatile.Write(ref _error, failure);
                throw;
            }

            refresh = _client.ApplyWriteAsync(key, result, targets, order, session, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (request != null)
            {
                QueryClient.ObserveCompletion(request);
            }

            if (key != null && !QueryClient.IsTargeted(targets, key))
            {
                targets = [.. targets, key];
            }
            _ = _client.InvalidateTargetsAsync(targets, session);
            throw;
        }
        try
        {
            await refresh.WaitAsync(token);
        }
        finally
        {
            _client.CheckWrite(session, token);
        }
        return result;
    }
}

/// <summary>Tracks a form or action that submits a write without a response body.</summary>
public sealed class MutationResult<TInput>
{
    private readonly MutationResult<TInput, bool> _mutation;

    internal MutationResult(QueryClient client, Func<TInput, CancellationToken, Task> execute,
        Func<TInput, QueryTarget[]> selectTargets)
    {
        _mutation = new(client, (input, token) => AwaitWriteAsync(execute(input, token)), selectTargets);
    }

    /// <summary>True during submission and the resulting refreshes.</summary>
    public bool IsPending => _mutation.IsPending;

    /// <summary>The last write failure. A new submission clears it.</summary>
    public Exception? Error => _mutation.Error;

    /// <summary>True for a failed write. A failed query refresh leaves this flag false.</summary>
    public bool IsError => _mutation.IsError;

    /// <summary>Submit once and await active refreshes. Refresh errors belong to their queries.</summary>
    /// <exception cref="InvalidOperationException">This handle already has a pending submission.</exception>
    public Task ExecuteAsync(TInput input, CancellationToken cancellationToken = default) =>
        _mutation.ExecuteAsync(input, cancellationToken);

    private static Task<bool> AwaitWriteAsync(Task task)
    {
        using var flow = ExecutionContext.SuppressFlow();
        return CompleteAsync(task);

        static async Task<bool> CompleteAsync(Task write)
        {
            await write.ConfigureAwait(false);
            return true;
        }
    }
}
