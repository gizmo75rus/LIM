using LIM.Connector.Protocols.Astm;

namespace LIM.UnitTests.Connector.TestDoubles;

internal sealed class TestAstmClock : IAstmClock
{
    private sealed record Wait(TimeSpan Due, TaskCompletionSource<bool> Completion, CancellationTokenRegistration Cancellation);
    private readonly List<Wait> _waits = new();
    private readonly object _gate = new();
    private TaskCompletionSource<bool> _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TimeSpan Elapsed { get; private set; }
    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
        if (duration == TimeSpan.Zero) return Task.CompletedTask;
        // Inline continuation posts the deadline before Advance returns. No real clock or sleep is used.
        var completion = new TaskCompletionSource<bool>();
        var cancellation = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        TaskCompletionSource<bool> changed;
        lock (_gate)
        {
            _waits.Add(new(Elapsed + duration, completion, cancellation));
            changed = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        changed.TrySetResult(true);
        return completion.Task;
    }
    public async Task WaitForPendingDelayAsync(TimeSpan duration)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                if (_waits.Any(wait => !wait.Completion.Task.IsCompleted && wait.Due - Elapsed == duration)) return;
                changed = _changed.Task;
            }
            await changed.WaitAsync(timeout.Token);
        }
    }
    public Task AdvanceAsync(TimeSpan duration) => Task.Run(() => Advance(duration));
    private void Advance(TimeSpan duration)
    {
        Wait[] ready;
        lock (_gate)
        {
            Elapsed += duration;
            ready = _waits.Where(wait => wait.Due <= Elapsed || wait.Completion.Task.IsCompleted).ToArray();
            foreach (var wait in ready) _waits.Remove(wait);
        }
        foreach (var wait in ready)
        {
            wait.Completion.TrySetResult(true);
            wait.Cancellation.Dispose();
        }
    }
}
