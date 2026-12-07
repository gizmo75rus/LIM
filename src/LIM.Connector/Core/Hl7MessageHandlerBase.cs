using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using LIM.Connector.Models;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

public abstract class Hl7MessageHandlerBase : MessageHandlerBase
{
    private string _remoteAddress = "";
    private Guid _sessionId;
    private DateTimeOffset _receivedAt;
    protected Hl7MessageHandlerBase(IHost host, ILogger logger, InstrumentOptions instrument, IInstrumentDataService data)
        : base(host, logger, instrument, data) => Host.MessageReceived += Received;
    private void Received(object? sender, ChannelDataEventArgs e)
    {
        var remote = e.RemoteAddress ?? Host.RemoteAddress ?? "";
        var sessionId = Host.Channel.GetSessionId(e.ConnectionId);
        var receivedAt = DateTimeOffset.UtcNow;
        EnqueueAsync(async () =>
        {
            _remoteAddress = remote; _sessionId = sessionId; _receivedAt = receivedAt;
            OnReceived(e.Data); await HandleHl7MessageAsync(e.Data, e.RawData).ConfigureAwait(false);
        });
    }
    protected virtual async Task HandleHl7MessageAsync(string hl7, string raw)
    {
        var segments = hl7.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || !segments[0].StartsWith("MSH", StringComparison.Ordinal) || segments[0].Length < 4)
            throw new FormatException("HL7 message has no MSH segment.");
        var separator = segments[0][3];
        var msh = segments[0].Split(separator);
        var messageType = GetField(msh, 8);
        var controlId = GetField(msh, 9);
        var type = FirstComponent(messageType);
        var msh15 = GetField(msh, 14);
        var msh16 = GetField(msh, 15);
        BeginMessage("HL7", controlId, hl7, _remoteAddress, _sessionId, receivedAt: _receivedAt);
        try
        {
            await SaveRawAsync(raw, _remoteAddress, hl7).ConfigureAwait(false);
            switch (type)
            {
                case "ORU": await ProcessOruAsync(segments, separator, raw, controlId, msh16).ConfigureAwait(false); break;
                case "ORM": await ProcessOrmAsync(segments, separator, controlId, msh16).ConfigureAwait(false); break;
                case "QRY": await ProcessQryAsync(segments, separator, controlId).ConfigureAwait(false); break;
                case "ACK": ProcessIncomingAck(segments, separator); break;
                default: throw new NotSupportedException("Unsupported HL7 message type: " + messageType);
            }
        }
        catch
        {
            if (ShouldSendAck(type, msh15, msh16, false)) SendAck(controlId, messageType, "AE", "Processing error");
            throw;
        }
        if (ShouldSendAck(type, msh15, msh16, true)) SendAck(controlId, messageType, "AA", "Message accepted");
    }
    protected abstract Task ProcessOruAsync(string[] segments, char fieldSep, string raw, string controlId, string msh16);
    protected virtual Task ProcessOrmAsync(string[] segments, char fieldSep, string controlId, string msh16)
        => throw new NotSupportedException("ORM processing is not implemented for this instrument.");
    protected virtual Task ProcessQryAsync(string[] segments, char fieldSep, string controlId)
        => throw new NotSupportedException("QRY processing is not implemented for this instrument.");
    protected virtual void ProcessIncomingAck(string[] segments, char fieldSep)
    {
        foreach (var segment in segments.Where(s => s.StartsWith("MSA")))
        {
            var fields = segment.Split(fieldSep);
            Logger.LogInformation("HL7 ACK {Code} for {ControlId}", GetField(fields, 1), GetField(fields, 2));
        }
    }
    protected virtual bool ShouldSendAck(string type, string msh15, string msh16, bool success)
        => type == "ORU" && (msh15 == "AL" || msh15 == (success ? "SU" : "ER"));
    protected void SendHl7(string message) { SendToHost(message); OnSent(message); }
    protected virtual void SendAck(string controlId, string originalType, string code, string text)
    {
        var eventType = originalType.Contains('^') ? originalType[originalType.IndexOf('^')..] : "";
        SendHl7($"MSH|^~\\&|{Instrument.SystemName}|LAB|{Instrument.Name}|LAB|{DateTime.Now:yyyyMMddHHmmss}||ACK{eventType}|{NextMessageControlId()}|P|2.3.1\rMSA|{code}|{controlId}|{text}\r");
    }
    protected string NextMessageControlId() => Guid.NewGuid().ToString("N");
    protected static string GetField(string[] fields, int index) => index >= 0 && index < fields.Length ? fields[index].Trim() : "";
    protected static string FirstComponent(string value) => Component(value, 0);
    protected static string Component(string value, int index) => GetField(value.Split('^'), index);
    public override async ValueTask DisposeAsync()
    {
        Host.MessageReceived -= Received;
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
