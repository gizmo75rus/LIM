using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Enums;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Core;
using LIM.Connector.Models;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class Saphir400MessageHandler : AstmMessageHandlerBase
{
    public Saphir400MessageHandler(IAstmHost host, ILogger<Saphir400MessageHandler> logger, InstrumentOptions instrument,
        IInstrumentDataService data, int maxMessageLength = 1024 * 1024) : base(host, logger, instrument, data, maxMessageLength) { }

    protected override async Task ProcessQueryMessageAsync(AstmMessage message)
    {
        var records = new List<string> { $"H|\\^&|||HOST^P_1|||||{Instrument.Name}||P|1|{DateTime.Now:yyyyMMddHHmmss}" };
        var patientNumber = 1;
        foreach (var query in message.Records.Where(r => AstmMessage.GetRecordType(r) == 'Q'))
        {
            var fields = query.Split(message.FieldDelimiter);
            if (fields.Length < 3) throw new FormatException("Incomplete Saphir400 query.");
            // The instrument places the sample identifier in the last component of Q-2.
            if (!fields[2].Contains(message.ComponentDelimiter)) continue;
            var barcode = fields[2].Split(message.ComponentDelimiter)[^1].Trim();
            if (barcode.Length == 0) continue;
            var analyses = (await GetOrdersAsync(barcode).ConfigureAwait(false)).SelectMany(order => order.Tests).ToList();
            records.Add($"P|{patientNumber++}");
            if (analyses.Count == 0)
            {
                Logger.LogInformation("No tests assigned to barcode {Barcode}", barcode);
                continue;
            }
            var tests = string.Join("\\", analyses.Select(a => $"^^^{a.AssayNumber}^{a.Code}^0"));
            records.Add($"O|1|{barcode}|0|{tests}|R||||||N||||Serum||||||||||O");
        }
        records.Add("L|1|N");
        await TrySendToAnalyzerAsync(records, expectedConnectionId: message.ConnectionId).ConfigureAwait(false);
    }
}
