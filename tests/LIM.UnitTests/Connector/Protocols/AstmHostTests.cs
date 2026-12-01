using System.Text;
using LIM.Connector.Behavior.Host;
using LIM.Connector.Configuration;
using LIM.Connector.Protocols.Astm;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;

namespace LIM.UnitTests.Connector.Protocols;

[Trait("Category", "Unit")]
public sealed class AstmHostTests
{
    private const char STX = '\u0002', ETX = '\u0003', EOT = '\u0004', ENQ = '\u0005', ACK = '\u0006', NAK = '\u0015', ETB = '\u0017';
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);
    private static AstmHost Create(TestTransportChannel channel, TestAstmClock? clock = null, AstmOptions? options = null)
        => new(channel, NullLogger<AstmHost>.Instance, options ?? new(), 1024 * 1024, clock ?? new TestAstmClock());
    private static string Frame(int number, string payload, char end = ETX)
    {
        var body = number + payload + end;
        var checksum = (Encoding.Latin1.GetBytes(body).Sum(value => (int)value) & 255).ToString("X2");
        return $"{STX}{body}{checksum}\r\n";
    }
    private static void AutoAck(TestTransportChannel channel) => channel.OnWrite = value =>
    {
        if (value == ENQ.ToString() || value.StartsWith(STX)) channel.Receive(ACK.ToString());
    };
    private static async Task Reach(AstmHost host, AstmSessionState state)
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        while (host.SessionState != state) await host.FlushAsync().WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task Connect_StandardProfile_WaitsForEnquiryWithoutSendingAck()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        await host.FlushAsync();

        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
        Assert.Empty(channel.Sent);
        channel.Receive(ENQ.ToString());
        await host.FlushAsync();
        Assert.Equal(ACK.ToString(), Assert.Single(channel.Sent));
    }

    [Fact]
    public async Task Receive_IntermediateAndDuplicateFrames_AssemblesRecordOnce()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);
        var first = Frame(1, "H|", ETB);

        channel.Receive(ENQ + first[..4]);
        channel.Receive(first[4..] + first + Frame(2, "one\r") + EOT);
        await host.FlushAsync();

        Assert.Equal(new[] { "H|one\r" }, received);
        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
        Assert.Equal(4, channel.Sent.Count(value => value == ACK.ToString()));
    }

    [Fact]
    public async Task Receive_InvalidChecksum_NaksThenAcceptsRetransmission()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);
        var valid = Frame(1, "H|one\r");

        channel.Receive(ENQ + valid[..^4] + "ZZ\r\n" + valid + EOT);
        await host.FlushAsync();

        Assert.Contains(NAK.ToString(), channel.Sent);
        Assert.Equal(new[] { "H|one\r" }, received);
    }

    [Fact]
    public async Task Receive_WrongInitialAndSkippedNumber_RejectsFramesWithoutAdvancingSequence()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);

        channel.Receive(ENQ + Frame(0, "H|wrong\r") + Frame(1, "H|first\r") + Frame(3, "P|wrong\r") + Frame(2, "P|second\r") + EOT);
        await host.FlushAsync();

        Assert.Equal(new[] { "H|first\r", "P|second\r" }, received);
        Assert.Equal(2, channel.Sent.Count(value => value == NAK.ToString()));
    }

    [Fact]
    public async Task Receive_FrameNumbersWrapFromSevenToZero_AcceptsAllRecords()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);

        channel.Receive(ENQ + string.Concat(Enumerable.Range(1, 8).Select(number => Frame(number % 8, $"P|{number}\r"))) + EOT);
        await host.FlushAsync();

        Assert.Equal(8, received.Count);
        Assert.Equal("P|8\r", received[^1]);
    }

    [Fact]
    public async Task SendRecords_ImmediateAckAndNak_RetriesIdenticalFrameWithoutLosingAck()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var attempts = 0;
        channel.OnWrite = value =>
        {
            if (value == ENQ.ToString()) channel.Receive(ACK.ToString());
            else if (value.StartsWith(STX)) channel.Receive((++attempts == 1 ? NAK : ACK).ToString());
        };

        var result = await host.SendRecordsAsync(new[] { "H|one" }).WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Completed, result.Status);
        Assert.Equal(1, result.ConfirmedRecords);
        var frames = channel.Sent.Where(value => value.StartsWith(STX)).ToArray();
        Assert.Equal(new[] { Frame(1, "H|one\r"), Frame(1, "H|one\r") }, frames);
        Assert.Equal(EOT.ToString(), channel.Sent.Last());
    }

    [Fact]
    public async Task SendRecords_UnexpectedReply_TreatsItAsNakCondition()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var attempts = 0;
        channel.OnWrite = value =>
        {
            if (value == ENQ.ToString()) channel.Receive(ACK.ToString());
            else if (value.StartsWith(STX)) channel.Receive(++attempts == 1 ? "?" : ACK.ToString());
        };

        var result = await host.SendRecordsAsync(new[] { "H|one" }).WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Completed, result.Status);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task SendRecords_SixNegativeReplies_AbortsWithEot()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        channel.OnWrite = value => { if (value == ENQ.ToString()) channel.Receive(ACK.ToString()); else if (value.StartsWith(STX)) channel.Receive(NAK.ToString()); };

        var result = await host.SendRecordsAsync(new[] { "H|one" }).WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Failed, result.Status);
        Assert.Equal(0, result.ConfirmedRecords);
        Assert.Equal(6, channel.Sent.Count(value => value.StartsWith(STX)));
        Assert.Equal(EOT.ToString(), channel.Sent.Last());
    }

    [Fact]
    public async Task SendRecords_EstablishmentTimeout_TerminatesInsteadOfRetryingEnquiry()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        var sending = host.SendRecordsAsync(new[] { "H|one" });
        await Reach(host, AstmSessionState.Establishing);
        await host.FlushAsync();

        await clock.AdvanceAsync(TimeSpan.FromSeconds(15));
        var result = await sending.WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Failed, result.Status);
        Assert.Equal(new[] { ENQ.ToString(), EOT.ToString() }, channel.Sent);
    }

    [Fact]
    public async Task SendRecords_FrameTimeout_AbortsWithoutRetransmittingFrame()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        channel.OnWrite = value => { if (value == ENQ.ToString()) channel.Receive(ACK.ToString()); };
        var sending = host.SendRecordsAsync(new[] { "H|one" });
        await Reach(host, AstmSessionState.WaitingForFrameReply);
        await host.FlushAsync();

        await clock.AdvanceAsync(TimeSpan.FromSeconds(15));
        var result = await sending.WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Failed, result.Status);
        Assert.Single(channel.Sent, value => value.StartsWith(STX));
        Assert.Equal(EOT.ToString(), channel.Sent.Last());
    }

    [Fact]
    public async Task SendRecords_NakToEnquiry_WaitsTenSecondsBeforeRetrying()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        var enquiries = 0;
        channel.OnWrite = value =>
        {
            if (value == ENQ.ToString()) channel.Receive((++enquiries == 1 ? NAK : ACK).ToString());
            else if (value.StartsWith(STX)) channel.Receive(ACK.ToString());
        };
        var sending = host.SendRecordsAsync(new[] { "H|one" });
        await Reach(host, AstmSessionState.WaitingAfterNak);
        await host.FlushAsync();

        await clock.AdvanceAsync(TimeSpan.FromSeconds(9)); await host.FlushAsync();
        Assert.Equal(1, enquiries);
        await clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.Equal(AstmTransmissionStatus.Completed, (await sending.WaitAsync(TestTimeout)).Status);
        Assert.Equal(2, enquiries);
    }

    [Fact]
    public async Task SendRecords_Contention_WaitsForNextEnquiryWithoutSendingAckOrEot()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        channel.OnWrite = value => { if (value == ENQ.ToString()) channel.Receive(ENQ.ToString()); };

        var result = await host.SendRecordsAsync(new[] { "H|one" }).WaitAsync(TestTimeout);
        Assert.Equal(AstmTransmissionStatus.Interrupted, result.Status);
        Assert.Equal(ENQ.ToString(), Assert.Single(channel.Sent));
        channel.Receive(ENQ + Frame(1, "P|peer\r") + EOT);
        await host.FlushAsync();

        Assert.Equal(2, channel.Sent.Count(value => value == ACK.ToString()));
        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
    }

    [Fact]
    public async Task Receive_ContentionWithoutSecondEnquiry_ReturnsToNeutralAfterTwentySeconds()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        channel.OnWrite = value => { if (value == ENQ.ToString()) channel.Receive(ENQ.ToString()); };
        await host.SendRecordsAsync(new[] { "H|one" }).WaitAsync(TestTimeout);
        await Reach(host, AstmSessionState.WaitingForPeerEnquiry); await host.FlushAsync();

        await clock.AdvanceAsync(TimeSpan.FromSeconds(20)); await host.FlushAsync();

        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
        Assert.Equal(ENQ.ToString(), Assert.Single(channel.Sent));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendRecords_ReceiverInterrupt_AcknowledgesFrameAndYieldsLine(bool peerTransmits)
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        channel.OnWrite = value => { if (value == ENQ.ToString()) channel.Receive(ACK.ToString()); else if (value.StartsWith(STX)) channel.Receive(EOT.ToString()); };

        var result = await host.SendRecordsAsync(new[] { "H|one", "P|two" }).WaitAsync(TestTimeout);
        Assert.Equal(AstmTransmissionStatus.Interrupted, result.Status);
        Assert.Equal(1, result.ConfirmedRecords);
        Assert.Single(channel.Sent, value => value.StartsWith(STX));
        Assert.Equal(AstmTransmissionStatus.Busy, (await host.SendRecordsAsync(new[] { "H|wait" })).Status);
        if (peerTransmits) channel.Receive(ENQ + Frame(1, "P|peer\r") + EOT);
        else await clock.AdvanceAsync(TimeSpan.FromSeconds(15));
        await host.FlushAsync();

        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
    }

    [Fact]
    public async Task Receive_PartialBytes_DoNotExtendThirtySecondFrameDeadline()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        channel.Receive(ENQ.ToString()); await host.FlushAsync();
        await clock.AdvanceAsync(TimeSpan.FromSeconds(20));
        channel.Receive(STX + "1H|part"); await host.FlushAsync();
        var ended = new List<AstmSessionEndReason>(); host.SessionEnded += (_, args) => ended.Add(args.Reason);

        await clock.AdvanceAsync(TimeSpan.FromSeconds(10)); await host.FlushAsync();

        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
        Assert.Equal(new[] { AstmSessionEndReason.TimedOut }, ended);
    }

    [Fact]
    public async Task SendRecords_CancellationWhileWaitingForReply_CompletesAndTerminates()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        using var cancel = new CancellationTokenSource();
        var sending = host.SendRecordsAsync(new[] { "H|one" }, cancel.Token);
        await Reach(host, AstmSessionState.Establishing);

        cancel.Cancel();
        var result = await sending.WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Cancelled, result.Status);
        Assert.Equal(EOT.ToString(), channel.Sent.Last());
    }

    [Fact]
    public async Task Dispose_WaitingForReply_CompletesPendingTransmissionAndTimers()
    {
        var channel = new TestTransportChannel();
        var host = Create(channel);
        var sending = host.SendRecordsAsync(new[] { "H|one" });
        await Reach(host, AstmSessionState.Establishing);

        await host.DisposeAsync();

        Assert.Equal(AstmTransmissionStatus.Cancelled, (await sending.WaitAsync(TestTimeout)).Status);
        Assert.Equal(AstmSessionState.Disposed, host.SessionState);
        await host.DisposeAsync();
    }

    [Fact]
    public async Task Receive_ReconnectedChannel_RejectsBytesFromPreviousConnection()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var oldId = channel.ConnectionId;
        channel.Receive(ENQ.ToString()); await host.FlushAsync();
        channel.Disconnect(); channel.Connect(); await host.FlushAsync();
        var sent = channel.Sent.Count;
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);

        channel.ReceiveBytes(Encoding.ASCII.GetBytes(ENQ + Frame(1, "H|old\r")), oldId);
        await host.FlushAsync();
        Assert.Equal(sent, channel.Sent.Count);
        channel.Receive(ENQ + Frame(1, "H|new\r") + EOT); await host.FlushAsync();

        Assert.Equal(new[] { "H|new\r" }, received);
    }

    [Fact]
    public async Task Receive_Latin1Bytes_PreservesChecksumAndOriginalRawData()
    {
        var channel = new TestTransportChannel { Encoding = Encoding.Latin1 };
        await using var host = Create(channel);
        var received = new List<LIM.Connector.Events.ChannelDataEventArgs>(); host.MessageReceived += (_, args) => received.Add(args);
        var frame = Frame(1, "H|é\r");

        channel.Receive(ENQ + frame + EOT); await host.FlushAsync();

        var record = Assert.Single(received);
        Assert.Equal("H|é\r", record.Data);
        Assert.Equal(frame, record.RawData);
    }

    [Fact]
    public async Task SendRecords_MultibytePayload_SplitsByWireBytesAndDecodesOnlyCompleteRecord()
    {
        var channel = new TestTransportChannel { Encoding = new UTF8Encoding(false) };
        await using var host = Create(channel, options: new AstmOptions { MaxFrameSize = 3 });
        AutoAck(channel);

        var result = await host.SendRecordsAsync(new[] { "H|Ж" }).WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Completed, result.Status);
        var frames = channel.SentBytes.Where(bytes => bytes[0] == STX).ToArray();
        Assert.Equal(2, frames.Length);
        Assert.All(frames, wire => Assert.True(wire.Length <= 10));
        var payload = frames.SelectMany(wire => wire.Skip(2).Take(wire.Length - 7)).ToArray();
        Assert.Equal("H|Ж\r", Encoding.UTF8.GetString(payload));
        Assert.Equal((byte)ETB, frames[0][^5]); Assert.Equal((byte)ETX, frames[1][^5]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Receive_MultipleRecordsInOneMessage_RequiresCompatibilitySetting(bool allow)
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel, options: new AstmOptions { Compatibility = new() { AllowMultipleRecordsPerMessage = allow } });
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);

        channel.Receive(ENQ + Frame(1, "H|one\rP|two\r") + EOT); await host.FlushAsync();

        Assert.Equal(allow ? 1 : 0, received.Count);
        Assert.Equal(allow ? 0 : 1, channel.Sent.Count(value => value == NAK.ToString()));
    }

    [Fact]
    public async Task Receive_OversizedFrame_RecoversForValidRetransmission()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel, options: new AstmOptions { MaxFrameSize = 8 });
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);

        channel.Receive(ENQ + Frame(1, "H|123456\r") + Frame(1, "H|ok\r") + EOT); await host.FlushAsync();

        Assert.Equal(new[] { "H|ok\r" }, received);
        Assert.Contains(NAK.ToString(), channel.Sent);
    }

    [Fact]
    public async Task Receive_MultibyteCharacterSplitAcrossFrames_DecodesOnlyAssembledRecord()
    {
        var channel = new TestTransportChannel { Encoding = new UTF8Encoding(false) };
        await using var host = Create(channel, options: new AstmOptions { MaxFrameSize = 3 });
        var records = new List<string>(); host.MessageReceived += (_, args) => records.Add(args.Data);
        var payload = Encoding.UTF8.GetBytes("H|Ж\r");

        channel.ReceiveBytes(new[] { (byte)ENQ }.Concat(AstmFrameCodec.Encode(1, payload.AsSpan(0, 3), false))
            .Concat(AstmFrameCodec.Encode(2, payload.AsSpan(3), true)).Append((byte)EOT).ToArray());
        await host.FlushAsync();

        Assert.Equal(new[] { "H|Ж\r" }, records);
    }

    [Fact]
    public async Task Receive_ValidChecksumButInvalidEncoding_RejectsWithoutLossyConversion()
    {
        var channel = new TestTransportChannel { Encoding = Encoding.ASCII };
        await using var host = Create(channel);
        var records = new List<string>(); host.MessageReceived += (_, args) => records.Add(args.Data);

        channel.ReceiveBytes(Encoding.Latin1.GetBytes(ENQ + Frame(1, "H|é\r") + EOT)); await host.FlushAsync();

        Assert.Empty(records);
        Assert.Contains(NAK.ToString(), channel.Sent);
    }

    [Fact]
    public async Task SendRecords_ConcurrentSend_ReturnsBusyWithoutReplacingPendingReply()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var first = host.SendRecordsAsync(new[] { "H|first" });
        await Reach(host, AstmSessionState.Establishing);

        var second = await host.SendRecordsAsync(new[] { "H|second" });
        channel.OnWrite = value => { if (value.StartsWith(STX)) channel.Receive(ACK.ToString()); };
        channel.Receive(ACK.ToString());

        Assert.Equal(AstmTransmissionStatus.Busy, second.Status);
        Assert.Equal(AstmTransmissionStatus.Completed, (await first.WaitAsync(TestTimeout)).Status);
        Assert.Single(channel.Sent, value => value == ENQ.ToString());
    }

    [Fact]
    public async Task SendRecords_OldConnectionId_DoesNotSendOnReplacementConnection()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var original = channel.ConnectionId;
        channel.Disconnect(); channel.Connect(); await host.FlushAsync();

        var result = await host.SendRecordsAsync(new[] { "H|old" }, expectedConnectionId: original);

        Assert.Equal(AstmTransmissionStatus.Busy, result.Status);
        Assert.Empty(channel.Sent);
    }

    [Fact]
    public async Task SendRecords_PeerRequestsLineDuringNakBackoff_ReceivesImmediately()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        channel.OnWrite = value => { if (value == ENQ.ToString()) channel.Receive(NAK.ToString()); };
        var sending = host.SendRecordsAsync(new[] { "H|waiting" });
        await Reach(host, AstmSessionState.WaitingAfterNak);

        channel.Receive(ENQ + Frame(1, "P|peer\r") + EOT);
        var result = await sending.WaitAsync(TestTimeout); await host.FlushAsync();

        Assert.Equal(AstmTransmissionStatus.Interrupted, result.Status);
        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
        Assert.Equal(2, channel.Sent.Count(value => value == ACK.ToString()));
    }

    [Fact]
    public async Task Connect_MetascanInitialization_UsesCancellableClockDelay()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock, new AstmOptions { Compatibility = new() { InitializeWithEnquiryAndEot = true } });
        await host.FlushAsync();
        Assert.Equal(ENQ.ToString(), Assert.Single(channel.Sent));

        await clock.AdvanceAsync(TimeSpan.FromMilliseconds(250)); await host.FlushAsync();

        Assert.Equal(new[] { ENQ.ToString(), EOT.ToString() }, channel.Sent);
        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
    }

    [Fact]
    public async Task Connect_MiuraProfile_RequiresEnquiryBeforeRecord()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel, options: new MiuraOptions().ConfigureAstm(new()));
        var records = new List<string>(); host.MessageReceived += (_, args) => records.Add(args.Data);

        channel.Receive(Frame(1, "H|one") + EOT); await host.FlushAsync();
        Assert.Empty(records); Assert.Empty(channel.Sent);
        channel.Receive(ENQ + Frame(1, "H|one") + EOT); await host.FlushAsync();

        Assert.Equal(new[] { "H|one\r" }, records);
        Assert.Equal(new[] { ACK.ToString(), ACK.ToString() }, channel.Sent);
    }

    [Fact]
    public async Task Receive_ObserverWaitsForSend_ProtocolActorContinuesProcessingReplies()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        AutoAck(channel);
        var result = new TaskCompletionSource<AstmTransmissionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.SessionEnded += (_, args) =>
        {
            if (!result.Task.IsCompleted)
                result.TrySetResult(host.SendRecordsAsync(new[] { "H|response" }).GetAwaiter().GetResult());
        };

        channel.Receive(ENQ + Frame(1, "P|request\r") + EOT);

        Assert.Equal(AstmTransmissionStatus.Completed, (await result.Task.WaitAsync(TestTimeout)).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendRecords_EmptyBatch_IdleAckRequiresVendorSetting(bool acknowledge)
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel, options: new AstmOptions { Compatibility = new() { SendIdleAcknowledgment = acknowledge } });

        var result = await host.SendRecordsAsync(Array.Empty<string>());

        Assert.Equal(AstmTransmissionStatus.Completed, result.Status);
        Assert.Equal(0, result.ConfirmedRecords);
        Assert.Equal(acknowledge ? new[] { ACK.ToString() } : Array.Empty<string>(), channel.Sent);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(63994)]
    public async Task Constructor_InvalidFrameSize_RejectsConfigurationBeforeAttachingCallbacks(int size)
    {
        var channel = new TestTransportChannel();

        Assert.Throws<ArgumentException>(() => Create(channel, options: new AstmOptions { MaxFrameSize = size }));
        await channel.DisposeAsync();
    }

    [Fact]
    public async Task SendRecords_AlreadyCancelled_DoesNotTransmitEnquiry()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        using var stop = new CancellationTokenSource(); stop.Cancel();

        var result = await host.SendRecordsAsync(new[] { "H|one" }, stop.Token);

        Assert.Equal(AstmTransmissionStatus.Cancelled, result.Status);
        Assert.Empty(channel.Sent);
    }

    [Fact]
    public async Task SendRecords_BlockedTerminationWrite_UsesBoundedCleanupAfterCancellation()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        using var stop = new CancellationTokenSource();
        var terminationStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.WriteOverride = async (bytes, cancellationToken) =>
        {
            if (bytes.Span[0] == EOT)
            {
                terminationStarted.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
        };
        var sending = host.SendRecordsAsync(new[] { "H|one" }, stop.Token);
        await Reach(host, AstmSessionState.Establishing);
        stop.Cancel();
        await terminationStarted.Task.WaitAsync(TestTimeout);
        await clock.WaitForPendingDelayAsync(TimeSpan.FromSeconds(15));
        // Reaching the clock's write budget, not the ACK deadline, releases the cancelled write.
        await clock.AdvanceAsync(TimeSpan.FromSeconds(15));

        Assert.Equal(AstmTransmissionStatus.Cancelled, (await sending.WaitAsync(TestTimeout)).Status);
    }

    [Fact]
    public async Task SendRecords_TransportThrowsEvenForEot_CompletesFailureAndCanRecover()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        channel.OnWrite = _ => throw new IOException("Network failure");

        var failed = await host.SendRecordsAsync(new[] { "H|one" }).WaitAsync(TestTimeout);
        channel.Connect(); await host.FlushAsync();
        channel.OnWrite = null; AutoAck(channel);
        var recovered = await host.SendRecordsAsync(new[] { "H|two" }).WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Failed, failed.Status);
        Assert.Equal(AstmTransmissionStatus.Completed, recovered.Status);
    }

    [Fact]
    public async Task SendRecords_RecordBoundaries_DoNotResetFrameSequence()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel); AutoAck(channel);

        var result = await host.SendRecordsAsync(Enumerable.Repeat("P|1", 10)).WaitAsync(TestTimeout);

        Assert.Equal(AstmTransmissionStatus.Completed, result.Status);
        Assert.Equal(10, result.ConfirmedRecords);
        Assert.Equal("1234567012", string.Concat(channel.Sent.Where(value => value.StartsWith(STX)).Select(value => value[1])));
    }
}
