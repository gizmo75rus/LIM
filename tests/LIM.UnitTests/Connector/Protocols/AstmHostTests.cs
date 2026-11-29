using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.Host;
using LIM.Connector.Configuration;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;

namespace LIM.UnitTests.Connector.Protocols;

[Trait("Category", "Unit")]
public sealed class AstmHostTests
{
    private static string Frame(int number, string payload, char end = '\x03')
    {
        var body = number + payload + end;
        // Independent checksum calculation makes frame fixtures independent of the production encoder.
        var checksum = (body.Aggregate(0, (sum, ch) => sum + ch) & 255).ToString("X2");
        return "\x02" + body + checksum + "\r\n";
    }

    [Fact]
    public async Task Receive_IntermediateAndDuplicateFrames_AssemblesPayloadOnce()
    {
        var channel = new TestTransportChannel();
        await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance, new AstmOptions { ValidateChecksum = true });
        var received = new List<string>();
        host.MessageReceived += (_, e) => received.Add(e.Data);
        var first = Frame(1, "H|", '\x17');

        channel.Receive("\x05" + first[..4]);
        channel.Receive(first[4..] + first + Frame(2, "one\r"));
        channel.Receive("\x04");

        Assert.Equal(new[] { "H|one\r" }, received);
        Assert.Equal(ChannelStatus.Idle, host.Status);
        Assert.Equal(4, channel.Sent.Count(s => s == "\x06"));
    }

    [Fact]
    public async Task Receive_InvalidChecksum_NaksThenAcceptsRetransmission()
    {
        var channel = new TestTransportChannel();
        await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance, new AstmOptions { ValidateChecksum = true });
        var received = new List<string>();
        host.MessageReceived += (_, e) => received.Add(e.Data);
        var valid = Frame(1, "H|one\r");
        var invalid = valid[..^4] + "ZZ\r\n";

        channel.Receive("\x05" + invalid + valid + "\x04");

        Assert.Contains("\x15", channel.Sent);
        Assert.Equal(new[] { "H|one\r" }, received);
    }

    [Fact]
    public async Task SendMessage_ImmediateAckAndNak_RetriesWithoutLosingAck()
    {
        var channel = new TestTransportChannel();
        await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance, new AstmOptions { AckTimeout = TimeSpan.FromSeconds(1) });
        var frameAttempts = 0;
        channel.OnWrite = value =>
        {
            if (value == "\x05") channel.Receive("\x06");
            else if (value.StartsWith('\x02')) channel.Receive(++frameAttempts == 1 ? "\x15" : "\x06");
        };

        Assert.True(host.EstablishSendMode());
        host.SendMessage("H|one\r");
        host.StopSendMode();

        Assert.Equal(2, frameAttempts);
        Assert.Equal(ChannelStatus.Idle, host.Status);
        var frames = channel.Sent.Where(s => s.StartsWith('\x02')).ToArray();
        Assert.Equal(Frame(1, "H|one\r"), frames[0]);
        Assert.Equal(frames[0], frames[1]);
    }

    [Fact]
    public async Task EstablishSendMode_NoAck_ThrowsWithinConfiguredTimeout()
    {
        var channel = new TestTransportChannel();
        await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance, new AstmOptions { AckTimeout = TimeSpan.FromMilliseconds(30), RetryCount = 0 });

        await Assert.ThrowsAsync<TimeoutException>(() => Task.Run(() => host.EstablishSendMode()).WaitAsync(TimeSpan.FromSeconds(3)));

        Assert.Equal(ChannelStatus.Idle, host.Status);
    }

    [Fact]
    public async Task Receive_IndependentHosts_DoesNotShareIntermediateFrames()
    {
        var first = new TestTransportChannel(); var second = new TestTransportChannel();
        await using var host1 = new AstmHost(first, NullLogger<AstmHost>.Instance);
        await using var host2 = new AstmHost(second, NullLogger<AstmHost>.Instance);
        var received = new List<string>();
        host2.MessageReceived += (_, e) => received.Add(e.Data);

        first.Receive("\x05" + Frame(1, "OLD", '\x17'));
        second.Receive("\x05" + Frame(1, "NEW") + "\x04");

        Assert.Equal(new[] { "NEW" }, received);
    }

    [Fact]
    public async Task Receive_MultibytePayload_ValidatesChecksumOfEncodedBytes()
    {
        var encoding = new System.Text.UTF8Encoding(false);
        var channel = new TestTransportChannel { Encoding = encoding };
        await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance, new AstmOptions { ValidateChecksum = true });
        var received = new List<string>();
        host.MessageReceived += (_, e) => received.Add(e.Data);
        const string body = "1H|Ж\r\x03";
        var checksum = (encoding.GetBytes(body).Sum(b => (int)b) & 255).ToString("X2");

        channel.Receive("\x05\x02" + body + checksum + "\r\n\x04");

        Assert.Equal(new[] { "H|Ж\r" }, received);
    }

    [Fact]
    public async Task Receive_Timeout_AbortsPartialTransmission()
    {
        var channel = new TestTransportChannel();
        await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance, new AstmOptions { ReceiveTimeout = TimeSpan.FromMilliseconds(30) });
        var error = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Error += (_, e) => error.TrySetResult(e);

        channel.Receive("\x05" + Frame(1, "PARTIAL", '\x17'));
        var message = await error.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Contains("timeout", message);
        Assert.Equal(ChannelStatus.Idle, host.Status);
    }
}
