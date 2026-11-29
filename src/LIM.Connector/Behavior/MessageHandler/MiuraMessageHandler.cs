using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class MiuraMessageHandler : AstmMessageHandlerBase
{
    public MiuraMessageHandler(IAstmHost host, ILogger<MiuraMessageHandler> logger, InstrumentOptions instrument,
        IInstrumentDataService data, int maxMessageLength = 1024 * 1024) : base(host, logger, instrument, data, maxMessageLength) { }

    protected override void ProcessQueryMessage(AstmMessage message)
    {
        var queryAll = false;
        foreach (var query in message.Records.Where(r => r.StartsWith("Q|", StringComparison.Ordinal)))
        {
            var fields = query.Split('|');
            if (fields.Length < 3) throw new FormatException("Incomplete Miura query.");
            queryAll |= fields[2].Trim() == "ALL";
        }
        var records = new List<string> { $"H|\\^&|||HOST^P_1|||||{Instrument.Name}||P|LIS2-A2|{DateTime.Now:yyyyMMddHHmmss}" };
        if (queryAll)
        {
            var patientNumber = 1;
            foreach (var group in Data.GetMiuraOrders(Instrument.Id).GroupBy(o => o.Barcode))
            {
                records.Add($"P|{patientNumber++}|");
                var orderNumber = 1;
                foreach (var order in group)
                    records.Add($"O|{orderNumber++}|{order.Barcode}|{order.Barcode}|^^^{order.AnalysisCode}|R||||||N||||{order.GetBioType()}|||{order.GetGender()}|||||||O|||||");
            }
        }
        records.Add("L|1|N");
        // The legacy driver did not mark Miura assignments as exported.
        TrySendToAnalyzer(records);
    }
}
