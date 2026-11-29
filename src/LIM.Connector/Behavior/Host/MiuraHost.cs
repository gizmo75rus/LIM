using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public sealed class MiuraHost : AstmHost
{
    public MiuraHost(ITransportChannel channel, ILogger<MiuraHost> logger, AstmOptions? options = null, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, Configure(options), maxMessageLength) { }
    private static AstmOptions Configure(AstmOptions? options)
    {
        var profile = (options ?? new()).Snapshot();
        profile.Compatibility.ReceiveWithoutEnquiry = true;
        profile.Compatibility.InitializeWithEnquiryAndEot = false;
        return profile;
    }
}
