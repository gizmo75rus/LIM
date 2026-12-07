using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Enums;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using LIM.Connector.Models;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class Hl7MessageHandler : Hl7MessageHandlerBase
{
    public Hl7MessageHandler(IHost host, ILogger<Hl7MessageHandler> logger, InstrumentOptions instrument, IInstrumentDataService data)
        : base(host, logger, instrument, data) { }
    protected override async Task ProcessOruAsync(string[] segments, char fieldSep, string raw, string controlId, string msh16)
    {
        string? patient = null, barcode = null;
        foreach (var segment in segments)
        {
            var f = segment.Split(fieldSep);
            switch (f[0])
            {
                case "PID": patient = FirstComponent(GetField(f, 3)); break;
                case "OBR": barcode = FirstComponent(GetField(f, 3)); break;
                case "OBX":
                    await SaveResultAsync(new ReceivedTestResult(patient, barcode, GetField(f, 3), GetField(f, 5), GetField(f, 6), GetField(f, 7), GetField(f, 8), GetField(f, 2), GetField(f, 14), raw));
                    break;
            }
        }

    }
}
