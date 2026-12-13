namespace De.Hochstaetter.HomeAutomationServer.Services.DataCollectors;

/// <summary>
/// One polling period spans the first hub connection through the last disconnect. Each collector waits for
/// the same period, and finishes its old reads before starting another, even on a very quick reconnect.
/// </summary>
public sealed class DevicePolling
{
    private readonly Lock gate = new();
    private readonly HashSet<string> connections = [];
    private TaskCompletionSource<CancellationToken> connected = NewSignal();
    private CancellationTokenSource? active;

    private static TaskCompletionSource<CancellationToken> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Connect(string connectionId)
    {
        lock (gate)
        {
            if (connections.Add(connectionId) && connections.Count == 1)
            {
                active = new CancellationTokenSource();
                connected.SetResult(active.Token);
            }
        }
    }

    public async Task DisconnectAsync(string connectionId)
    {
        CancellationTokenSource ended;
        Task cancellation;

        lock (gate)
        {
            if (!connections.Remove(connectionId) || connections.Count != 0)
            {
                return;
            }

            ended = active!;
            active = null;
            connected = NewSignal();
            cancellation = ended.CancelAsync();
        }

        using (ended)
        {
            await cancellation.ConfigureAwait(false);
        }
    }

    /// <summary>Run a collector loop each time polling resumes. A settings restart cancels even an idle wait.</summary>
    public async Task RunAsync(Func<CancellationToken, Task> poll, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            Task<CancellationToken> next;
            lock (gate)
            {
                next = connected.Task;
            }

            CancellationToken period;
            try
            {
                period = await next.WaitAsync(stopping).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return;
            }

            using var run = CancellationTokenSource.CreateLinkedTokenSource(period, stopping);
            try
            {
                run.Token.ThrowIfCancellationRequested();
                await poll(run.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (run.IsCancellationRequested)
            {
                // The last connection left, or the collector was stopped.
            }
        }
    }
}
