namespace LIM.Connector.Protocols.Astm;

/// <summary>Small .NET 6-compatible seam for deterministic protocol deadlines.</summary>
internal interface IAstmClock
{
    TimeSpan Elapsed { get; }
    Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken);
}

internal sealed class SystemAstmClock : IAstmClock
{
    public static SystemAstmClock Instance { get; } = new();
    private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();
    public TimeSpan Elapsed => _watch.Elapsed;
    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken) => Task.Delay(duration, cancellationToken);
}
