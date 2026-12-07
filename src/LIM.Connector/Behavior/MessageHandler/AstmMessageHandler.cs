using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Enums;
using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using LIM.Connector.Models;
using LIM.Connector.Protocols.Astm;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class AstmMessageHandler : AstmMessageHandlerBase
{
    public AstmMessageHandler(IAstmHost host, ILogger<AstmMessageHandler> logger, InstrumentOptions instrument, IInstrumentDataService data, int maxMessageLength = 1024 * 1024)
        : base(host, logger, instrument, data, maxMessageLength) { }
}