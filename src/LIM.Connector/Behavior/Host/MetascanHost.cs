using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public sealed class MetascanHost : AstmHost
{
    public MetascanHost(ITransportChannel channel, ILogger<MetascanHost> logger, AstmOptions? options = null, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, Configure(options), maxMessageLength) { }
    private static AstmOptions Configure(AstmOptions? options)
    {
        var profile = (options ?? new()).Snapshot();
        profile.Compatibility.InitializeWithEnquiryAndEot = true;
        profile.Compatibility.ReceiveWithoutEnquiry = false;
        profile.Compatibility.SendIdleAcknowledgment = true;
        return profile;
    }
}
