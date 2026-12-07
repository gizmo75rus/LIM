using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using LIM.Connector.Models;
using LIM.Connector.Protocols.Astm;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

public abstract class AstmMessageHandlerBase : MessageHandlerBase
{
    private AstmMessage? _current;
    private readonly Queue<(AstmMessage Message, int ConnectionVersion)> _queries = new();
    private readonly StringBuilder _partialRecord = new();
    private readonly List<string> _partialRaw = new();
    private readonly int _maxMessageLength;
    private int _messageLength;
    private int _connectionVersion;
    private bool _hasPatient;
    private bool _hasOrder;
    private bool _retryQuery;
    protected IAstmHost AstmHost { get; }
    protected const char CR = '\u000D'; // 0x0D — завершение записи LIS02

    protected AstmMessageHandlerBase(IAstmHost host, ILogger logger, InstrumentOptions instrument, IInstrumentDataService data, int maxMessageLength = 1024 * 1024)
        : base(host, logger, instrument, data)
    {
        _maxMessageLength = maxMessageLength; AstmHost = host;
        Host.MessageReceived += Receive;
        AstmHost.SessionEnded += Ended;
        AstmHost.LineAvailable += Available;
        Host.ConnectionClosed += Closed;
    }
    private void Receive(object? sender, ChannelDataEventArgs args)
    {
        var remote = args.RemoteAddress ?? Host.RemoteAddress ?? "";
        var version = Volatile.Read(ref _connectionVersion);
        EnqueueAsync(async () =>
        {
            OnReceived(args.Data);
            try { await ParseChunkAsync(args.Data, args.RawData, remote, version, args.ConnectionId).ConfigureAwait(false); }
            catch { ClearPartial(); throw; }
        });
    }
    private async Task ParseChunkAsync(string data, string raw, string remote, int version, long connectionId)
    {
        _partialRaw.Add(raw);
        foreach (var ch in data)
        {
            if (++_messageLength > _maxMessageLength) throw new FormatException("LIS02 message exceeds configured limit.");
            if (ch != CR) { _partialRecord.Append(ch); continue; }
            var record = _partialRecord.ToString(); _partialRecord.Clear();
            if (record.Length == 0) continue;
            if (record.Any(value => (value < 32 && value is not ('\u0007' or '\u0009' or '\u000B' or '\u000C')) || value is '\u007F' or '\u00FF'))
                throw new FormatException("Restricted LIS02 character in record.");
            ValidateRecord(record);
            var type = AstmMessage.GetRecordType(record);
            if (type == 'H')
            {
                if (_current != null) throw new FormatException("LIS02 header before message terminator.");
                if (record.Length < 6 || record[1] != record[5] || record.Substring(1, 4).Distinct().Count() != 4)
                    throw new FormatException("LIS02 header must define four distinct delimiters.");
                _current = new AstmMessage
                {
                    RemoteAddress = remote,
                    ConnectionId = connectionId,
                    ConnectionVersion = version,
                    FieldDelimiter = record[1],
                    RepeatDelimiter = record[2],
                    ComponentDelimiter = record[3],
                    EscapeDelimiter = record[4]
                };
                var fields = record.Split(record[1]);
                if (fields.Length > 2 && fields[2].Length != 0) _current.ExternalMessageId = fields[2];
                _current.Context = new InstrumentMessageContext
                {
                    Id = Guid.NewGuid(), ConsumerInstrumentId = ConsumerInstrumentId,
                    SessionId = Host.Channel.GetSessionId(connectionId), Profile = Instrument.Profile,
                    Format = "LIS02", ExternalMessageId = _current.ExternalMessageId,
                    RemoteAddress = remote, ReceivedAt = DateTimeOffset.UtcNow
                };
                _hasPatient = _hasOrder = false;
            }
            if (_current == null) throw new FormatException("LIS02 record without header.");
            if (record.Length < 2 || record[1] != _current.FieldDelimiter) throw new FormatException("LIS02 record uses an unexpected delimiter.");
            if (type == 'P') { _hasPatient = true; _hasOrder = false; }
            else if (type == 'O')
            {
                if (!_hasPatient) throw new FormatException("LIS02 order requires a patient record.");
                _hasOrder = true;
            }
            else if (type == 'R' && !_hasOrder) throw new FormatException("LIS02 result requires an order record.");
            else if (type is 'Q' or 'S') _hasPatient = _hasOrder = false;
            else if (type is not ('H' or 'R' or 'C' or 'M' or 'L')) throw new FormatException("Unknown LIS02 record type.");

            // LIS02 §4.2 permits saving more frequently than hierarchy changes. One atomic record
            // checkpoint avoids losing acknowledged data even if the later L/EOT never arrives.
            await Data.SaveRecordAsync(new ProtocolRecordData
            {
                Id = InstrumentIdentity.Create(_current.Context!.Id.ToString(), (_current.Records.Count + 1).ToString()),
                Context = _current.Context, Number = _current.Records.Count + 1, Text = record + CR, IsComplete = type == 'L'
            }).ConfigureAwait(false);
            _current.Records.Add(record);
            foreach (var frame in _partialRaw) if (!_current.RawData.Contains(frame)) _current.RawData.Add(frame);
            if (!_current.RawData.Contains(raw)) _current.RawData.Add(raw);
            _partialRaw.Clear();
            if (type != 'L') continue;
            var message = _current; _current = null; _messageLength = 0;
            // Persistence no longer depends on EOT. Replies wait for the peer to release the line.
            var logical = string.Join(CR, message.Records) + CR;
            BeginMessage("LIS02", message.ExternalMessageId, logical, message.RemoteAddress,
                message.Context!.SessionId, message.Context.Id, message.Context.ReceivedAt);
            await SaveRawAsync(string.Concat(message.RawData), message.RemoteAddress, logical).ConfigureAwait(false);
            await ProcessMessageAsync(message).ConfigureAwait(false);
            if (message.IsQuery) _queries.Enqueue((message, message.ConnectionVersion));
        }
    }
    private void Ended(object? sender, AstmSessionEndedEventArgs args) => EnqueueAsync(async () =>
    {
        var incomplete = _current != null || _partialRecord.Length != 0;
        ClearPartial();
        if (incomplete) OnError("Incomplete LIS02 message at end of ASTM session; saved checkpoints are retained.");
        if (args.Reason is AstmSessionEndReason.Disconnected or AstmSessionEndReason.Cancelled) return;
        await ProcessQueriesAsync().ConfigureAwait(false);
    });
    private void Available(object? sender, EventArgs args) => EnqueueAsync(ProcessQueriesAsync);
    private async Task ProcessQueriesAsync()
    {
        var count = _queries.Count;
        while (count-- > 0 && _queries.TryDequeue(out var query))
        {
            if (query.ConnectionVersion != _connectionVersion || query.Message.ConnectionId != Host.Channel.ConnectionId) continue;
            _retryQuery = false;
            try
            {
                EnsureCurrentSession();
                await ProcessQueryMessageAsync(query.Message).ConfigureAwait(false);
            }
            catch (Exception ex) { OnError(ex.Message); }
            if (_retryQuery) { _queries.Enqueue(query); break; }
        }
    }
    private void Closed(object? sender, EventArgs args)
    {
        Interlocked.Increment(ref _connectionVersion);
        Enqueue(() => { ClearPartial(); _queries.Clear(); });
    }
    private void ClearPartial()
    {
        _current = null; _partialRecord.Clear(); _partialRaw.Clear(); _messageLength = 0;
        _hasPatient = _hasOrder = false;
    }
    // A protocol error must never delete completed messages or already persisted checkpoints.
    protected virtual void ValidateRecord(string record) { }
    protected virtual async Task ProcessMessageAsync(AstmMessage message)
    {
        if (message.IsResult) await ProcessResultMessageAsync(message).ConfigureAwait(false);
        if (message.IsOrder) await ProcessOrderMessageAsync(message).ConfigureAwait(false);
    }
    protected virtual Task ProcessQueryMessageAsync(AstmMessage message) => Task.CompletedTask;
    protected virtual Task ProcessOrderMessageAsync(AstmMessage message) => Task.CompletedTask;
    protected virtual Task ProcessResultMessageAsync(AstmMessage message) => Task.CompletedTask;
    protected async Task<bool> TrySendToAnalyzerAsync(IEnumerable<string> records, CancellationToken cancellationToken = default, long? expectedConnectionId = null)
    {
        EnsureCurrentSession();
        var batch = records.ToArray();
        var result = await AstmHost.SendRecordsAsync(batch, cancellationToken, expectedConnectionId).ConfigureAwait(false);
        if (result.Status != AstmTransmissionStatus.Completed)
        {
            _retryQuery = result.Status is AstmTransmissionStatus.Busy or AstmTransmissionStatus.Interrupted;
            if (!_retryQuery) OnError(result.Error ?? result.Status.ToString());
            return false;
        }
        foreach (var record in batch) OnSent(record);
        return true;
    }
    public override async ValueTask DisposeAsync()
    {
        Host.MessageReceived -= Receive; AstmHost.SessionEnded -= Ended; AstmHost.LineAvailable -= Available; Host.ConnectionClosed -= Closed;
        await base.DisposeAsync().ConfigureAwait(false);
    }
}


