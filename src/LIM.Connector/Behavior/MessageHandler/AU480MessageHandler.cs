using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Enums;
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
        EnqueueAsync(async () =>
        {
            var record = e.Data;
            OnReceived(record);
            if (record is "RB" or "DB" or "RE" or "DE" or "SE") return;
            if (record.StartsWith('D')) { BeginMessage("AU480", null, record); await SaveRawAsync(e.RawData, remote).ConfigureAwait(false); return; }
            if (!record.StartsWith('R')) throw new FormatException("Unknown AU480 message.");
            if (record.Length < 33) throw new FormatException("Incomplete AU480 request.");
            var prefix = record.Substring(1, 12);
            var barcode = record.Substring(13, 20);
            var codes = string.IsNullOrWhiteSpace(barcode) ? "" : string.Concat((await GetOrdersAsync(barcode.Replace(" ", "")).ConfigureAwait(false))
                .SelectMany(order => order.Tests).Select(analysis => analysis.AssayNumber));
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
