using LIM.Connector.Behavior.Host;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;

namespace LIM.UnitTests.Connector.Protocols;

[Trait("Category", "Unit")]
public sealed class BeckmanCoulterHostTests
{
    [Fact]
    public async Task Receive_FragmentedAndCoalescedFrames_PreservesMessageBoundaries()
    {
        var channel = new TestTransportChannel();
        await using var host = new BeckmanCoulterHost(channel, NullLogger<BeckmanCoulterHost>.Instance);
        var received = new List<string>();
        host.MessageReceived += (_, e) => received.Add(e.Data);

        channel.Receive("\x02R 0003");
        Assert.Empty(received);
        channel.Receive("01 0001\x03\x02SE\x03");

        Assert.Equal(new[] { "R 000301 0001", "SE" }, received);
    }
}
