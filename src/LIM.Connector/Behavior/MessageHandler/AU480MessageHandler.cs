using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class AU480MessageHandler : MessageHandlerBase
{
    public AU480MessageHandler(IHost host, ILogger<AU480MessageHandler> logger, InstrumentOptions instrument, IInstrumentDataService data)
        : base(host, logger, instrument, data) => Host.MessageReceived += Received;
    private void Received(object? sender, ChannelDataEventArgs e)
    {
        var remote = (Host.RemoteAddress ?? "");
        Enqueue(() =>
        {
            var record = e.Data;
            OnReceived(record);
            if (record is "RB" or "DB" or "RE" or "DE" or "SE") return;
            if (record.StartsWith('D')) { SaveRaw(e.RawData, remote); return; }
            if (!record.StartsWith('R')) throw new FormatException("Unknown AU480 message.");
            if (record.Length < 33) throw new FormatException("Incomplete AU480 request.");
            var prefix = record.Substring(1, 12);
            var barcode = record.Substring(13, 20);
            var codes = string.IsNullOrWhiteSpace(barcode) ? "" : string.Concat(Data.GetOrders(ConsumerInstrumentId, barcode.Replace(" ", ""))
                .SelectMany(order => order.Analyses).Select(analysis => analysis.AssayNumber));
            Send("S" + prefix + barcode + "    E" + codes);
            Send("SE");
        });
    }
    private void Send(string record) { SendToHost("\x02" + record + "\x03"); OnSent(record); }
    public override async ValueTask DisposeAsync()
    {
        Host.MessageReceived -= Received;
        await base.DisposeAsync().ConfigureAwait(false);
    }
}
