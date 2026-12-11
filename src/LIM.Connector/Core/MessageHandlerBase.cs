using System.Threading.Channels;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

/// <summary>One ordered consumer per instrument. Transport callbacks never wait for LIS calls or protocol ACKs.</summary>
public abstract class MessageHandlerBase : IMessageHandler
{
    protected readonly IHost Host;
    protected readonly ILogger Logger;
    protected readonly InstrumentOptions Instrument;
    protected readonly Guid ConsumerInstrumentId;
    protected readonly IInstrumentDataService Data;
    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly Task _consumer;
    private int _sessionVersion;
    private int _processingVersion;
    private int _itemNumber;
    protected InstrumentMessageContext MessageContext { get; private set; } = null!;
    private readonly Guid _fallbackSession = Guid.NewGuid();
    public event EventHandler<string>? MessageReceived;
    public event EventHandler<string>? MessageSent;
    public event EventHandler<string>? Error;
    public event EventHandler<string>? Info;

    protected MessageHandlerBase(IHost host, ILogger logger, InstrumentOptions instrument, IInstrumentDataService data)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        if (instrument.ConsumerInstrumentId == Guid.Empty)
            throw new ArgumentException("ConsumerInstrumentId must identify an installed instrument.", nameof(instrument));
        // The identity belongs to this handler for its entire lifetime, including queued operations.
        ConsumerInstrumentId = instrument.ConsumerInstrumentId;
        Host = host; Logger = logger; Instrument = instrument; Data = data;
        Host.Error += ProtocolError;
        Host.ConnectionClosed += ConnectionClosed;
        _consumer = Task.Run(ConsumeAsync);
        BeginMessage("Unknown", null, "");
    }

    protected bool Enqueue(Action action)
        => EnqueueAsync(() => { action(); return Task.CompletedTask; });
    protected bool EnqueueAsync(Func<Task> action)
    {
        var version = Volatile.Read(ref _sessionVersion);
        return _work.Writer.TryWrite(async () => { _processingVersion = version; await action().ConfigureAwait(false); });
    }
    private void ConnectionClosed(object? sender, EventArgs args) => Interlocked.Increment(ref _sessionVersion);
    protected bool IsCurrentSession => _processingVersion == Volatile.Read(ref _sessionVersion);
    protected void EnsureCurrentSession()
    {
        if (!IsCurrentSession) throw new IOException("Instrument session changed during message processing.");
    }
    protected void SendToHost(string message) { EnsureCurrentSession(); Host.SendMessage(message); }
    private void ProtocolError(object? sender, string message) => Enqueue(() => OnProtocolError(message));
    protected virtual void OnProtocolError(string message) => OnError(message);
    private async Task ConsumeAsync()
    {
        await foreach (var action in _work.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { await action().ConfigureAwait(false); }
            catch (Exception ex) { Logger.LogError(ex, "Instrument message processing failed"); OnError(ex.Message); }
        }
    }
    protected void OnReceived(string value) => MessageReceived?.Invoke(this, value);
    protected void OnSent(string value) => MessageSent?.Invoke(this, value);
    protected void OnError(string value) { Logger.LogError("{Message}", value); Error?.Invoke(this, value); }
    protected void OnInfo(string value) { Logger.LogInformation("{Message}", value); Info?.Invoke(this, value); }
    protected void BeginMessage(string format, string? externalId, string logicalMessage, string? remote = null,
        Guid? sessionId = null, Guid? acquisitionId = null, DateTimeOffset? receivedAt = null)
    {
        _itemNumber = 0;
        MessageContext = new InstrumentMessageContext
        {
            Id = string.IsNullOrEmpty(externalId) ? Guid.NewGuid() : InstrumentIdentity.Create(
                ConsumerInstrumentId.ToString(), format, Instrument.Profile.ToString(), externalId, InstrumentIdentity.Hash(logicalMessage)),
            ConsumerInstrumentId = ConsumerInstrumentId,
            SessionId = sessionId ?? (Host.Channel.SessionId == Guid.Empty ? _fallbackSession : Host.Channel.SessionId),
            AcquisitionId = acquisitionId, Profile = Instrument.Profile,
            Format = format, ExternalMessageId = externalId, ReceivedAt = receivedAt ?? DateTimeOffset.UtcNow,
            RemoteAddress = remote ?? Host.RemoteAddress ?? ""
        };
    }

    protected async Task<IReadOnlyList<PreparedOrder>> GetOrdersAsync(string? barcode, CancellationToken ct = default)
    {
        var response = await Data.GetOrdersAsync(ConsumerInstrumentId, barcode, ct).ConfigureAwait(false);
        if (!response.IsReady) throw new IOException("Assignments have not been synchronized with the LIS.");
        var prepared = new List<PreparedOrder>();
        foreach (var order in response.Orders)
        {
            var errors = OrderContractValidation.Validate(order);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
            if (order.ConsumerInstrumentId != ConsumerInstrumentId || (barcode != null && order.Specimen.Barcode != barcode))
                throw new InvalidOperationException("The assignment does not match the instrument or requested barcode.");
            var tests = order.Tests.Select(test =>
            {
                if (order is OrderData { TestConfigurationVersion: not null } && string.IsNullOrWhiteSpace(test.InstrumentTestCode))
                    throw new InvalidOperationException($"Frozen instrument code is missing for test {test.TestId}.");
                var mapping = !string.IsNullOrWhiteSpace(test.InstrumentTestCode)
                    ? new InstrumentTestMappingData { ConsumerInstrumentId = ConsumerInstrumentId, TestId = test.TestId,
                        InstrumentTestCode = test.InstrumentTestCode, InstrumentAssayNumber = test.InstrumentAssayNumber }
                    : response.TestMappings.SingleOrDefault(m => m.ConsumerInstrumentId == ConsumerInstrumentId && m.TestId == test.TestId);
                if (mapping == null || string.IsNullOrWhiteSpace(mapping.InstrumentTestCode))
                    throw new InvalidOperationException($"No instrument code configured for test {test.TestId}.");
                if (new[] { mapping.InstrumentTestCode, mapping.InstrumentAssayNumber }.Any(value =>
                        value?.Any(ch => char.IsControl(ch) || ch is '|' or '^' or '~' or '\\' or '&') == true))
                    throw new InvalidOperationException("Instrument test mapping contains protocol delimiters or control characters.");
                return new PreparedTest(test, mapping.InstrumentTestCode, mapping.InstrumentAssayNumber ?? mapping.InstrumentTestCode);
            }).ToArray();
            prepared.Add(new PreparedOrder(order, tests));
        }
        return prepared;
    }

    protected Task<AcceptanceStatus> SaveRawAsync(string raw, string? remote = null, string? logical = null, CancellationToken ct = default) =>
        Data.SaveMessageAsync(new ReceivedInstrumentMessage
        {
            Id = MessageContext.Id,
            Context = MessageContext with { RemoteAddress = remote ?? MessageContext.RemoteAddress }, RawMessage = raw, LogicalMessage = logical
        }, ct);

    protected Task<AcceptanceStatus> SaveResultAsync(ReceivedTestResult result, CancellationToken ct = default)
    {
        PrepareResult(result, "result");
        return Data.AcceptResultAsync(result, ct);
    }

    protected Task<AcceptanceStatus> SaveQualityControlAsync(ReceivedQualityControlResult result, CancellationToken ct = default)
    {
        PrepareResult(result, "qc");
        return Data.AcceptQualityControlAsync(result, ct);
    }

    private void PrepareResult(ReceivedResultMessage result, string kind)
    {
        result.Id = InstrumentIdentity.Create(MessageContext.Id.ToString(), kind, (++_itemNumber).ToString(System.Globalization.CultureInfo.InvariantCulture));
        result.Context = MessageContext; result.SourceMessageId = MessageContext.Id;
        result.ConsumerInstrumentId = ConsumerInstrumentId; result.ReceivedAt = MessageContext.ReceivedAt;
        result.InstrumentStatus ??= result.Details?.Status;
        result.MeasuredAt ??= ReceivedResultMessage.ParseObservationTime(result.ObservationTime);
        if (result.Details != null) result.Comments.AddRange(result.Details.Comments.Select(c => c.Text));
    }
    public Task DrainAsync(CancellationToken cancellationToken = default)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Enqueue(() => done.TrySetResult(true))) return _consumer.WaitAsync(cancellationToken);
        return done.Task.WaitAsync(cancellationToken);
    }
    public virtual async ValueTask DisposeAsync()
    {
        Host.Error -= ProtocolError;
        Host.ConnectionClosed -= ConnectionClosed;
        _work.Writer.TryComplete();
        await _consumer.ConfigureAwait(false);
    }
}
