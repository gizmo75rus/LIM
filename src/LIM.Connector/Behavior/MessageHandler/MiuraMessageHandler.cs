using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class MiuraMessageHandler : AstmMessageHandlerBase
{
    public MiuraMessageHandler(IAstmHost host, ILogger<MiuraMessageHandler> logger, InstrumentOptions instrument,
        IInstrumentDataService data, int maxMessageLength = 1024 * 1024) : base(host, logger, instrument, data, maxMessageLength) { }

    protected override async Task ProcessQueryMessageAsync(AstmMessage message)
    {
        var queryAll = false;
        foreach (var query in message.Records.Where(r => AstmMessage.GetRecordType(r) == 'Q'))
        {
            var fields = query.Split(message.FieldDelimiter);
            if (fields.Length < 3) throw new FormatException("Incomplete Miura query.");
            queryAll |= fields[2].Trim() == "ALL";
        }
        var records = new List<string> { $"H|\\^&|||HOST^P_1|||||{Instrument.Name}||P|LIS2-A2|{DateTime.Now:yyyyMMddHHmmss}" };
        if (queryAll)
        {
            var patientNumber = 1;
            foreach (var order in Data.GetOrders(Instrument.Id))
            {
                if (order.Analyses.Count == 0) continue;
                records.Add($"P|{patientNumber++}|");
                var orderNumber = 1;
                foreach (var analysis in order.Analyses)
                    records.Add($"O|{orderNumber++}|{order.Barcode}|{order.Barcode}|^^^{analysis.Code}|R||||||N||||{GetBioType(order.Biomaterial)}|||{GetGender(order.Patient.Gender)}|||||||O|||||");
            }
        }
        records.Add("L|1|N");
        // The legacy driver did not mark Miura assignments as exported.
        await TrySendToAnalyzerAsync(records, expectedConnectionId: message.ConnectionId).ConfigureAwait(false);
    }

    // Preserve legacy defaults for absent values. Unsupported materials must not be sent as serum.
    private static string GetBioType(Biomaterial biomaterial) => biomaterial switch
    {
        Biomaterial.Urine => "U",
        Biomaterial.Serum or Biomaterial.Unknown => "S",
        _ => throw new NotSupportedException($"Miura biomaterial is not supported: {biomaterial}.")
    };

    private static string GetGender(PatientGender gender) => gender switch
    {
        PatientGender.Female => "F",
        PatientGender.Male or PatientGender.Unknown => "M",
        _ => throw new ArgumentOutOfRangeException(nameof(gender))
    };
}
