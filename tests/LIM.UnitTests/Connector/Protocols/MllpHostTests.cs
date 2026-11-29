using LIM.Connector.Behavior.Host;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;

namespace LIM.UnitTests.Connector.Protocols;

[Trait("Category", "Unit")]
public sealed class MllpHostTests
{
    [Fact]
    public async Task Receive_Utf8SplitAcrossReads_DecodesAtTheHostBoundary()
    {
        var channel = new TestTransportChannel { Encoding = new System.Text.UTF8Encoding(false) };
        await using var host = new MllpHost(channel, NullLogger<MllpHost>.Instance);
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);
        var wire = System.Text.Encoding.UTF8.GetBytes("\x0bMSH|Ж\r\x1c\r");

        channel.ReceiveBytes(wire.AsMemory(0, 6));
        channel.ReceiveBytes(wire.AsMemory(6));

        Assert.Equal(new[] { "MSH|Ж\r" }, received);
    }
    [Fact]
    public async Task Receive_FragmentedAndCoalescedFrames_PublishesCompleteMessagesInOrder()
    {
        // Arrange
        var channel = new TestTransportChannel();
        await using var host = new MllpHost(channel, NullLogger<MllpHost>.Instance);
        var received = new List<string>();
        host.MessageReceived += (_, e) => received.Add(e.Data);

        // Act
        channel.Receive("noise\x0bMSH|one\r\x1c");
        Assert.Empty(received);
        channel.Receive("\r\x0bMSH|two\r\x1c\r");

        // Assert
        Assert.Equal(new[] { "MSH|one\r", "MSH|two\r" }, received);
    }

    [Fact]
    public async Task Receive_ReconnectedWithPartialFrame_DiscardsPreviousSession()
    {
        var channel = new TestTransportChannel();
        await using var host = new MllpHost(channel, NullLogger<MllpHost>.Instance);
        var received = new List<string>();
        host.MessageReceived += (_, e) => received.Add(e.Data);

        channel.Receive("\x0bOLD");
        channel.Disconnect();
        channel.Connect();
        channel.Receive("TAIL\x1c\r\x0bNEW\x1c\r");

        Assert.Equal(new[] { "NEW" }, received);
    }

    [Fact]
    public async Task Receive_OversizedFrame_ReportsErrorAndAcceptsNextFrame()
    {
        var channel = new TestTransportChannel();
        await using var host = new MllpHost(channel, NullLogger<MllpHost>.Instance, 16);
        var errors = new List<string>();
        var received = new List<string>();
        host.Error += (_, e) => errors.Add(e);
        host.MessageReceived += (_, e) => received.Add(e.Data);

        channel.Receive("\x0b" + new string('X', 17));
        channel.Receive("\x0bOK\x1c\r");

        Assert.Single(errors);
        Assert.Equal(new[] { "OK" }, received);
    }

    [Fact]
    public async Task SendMessage_Payload_WritesMllpEnvelope()
    {
        var channel = new TestTransportChannel();
        await using var host = new MllpHost(channel, NullLogger<MllpHost>.Instance);

        host.SendMessage("MSH|test\r");

        Assert.Equal("\x0bMSH|test\r\x1c\r", Assert.Single(channel.Sent));
    }
}
