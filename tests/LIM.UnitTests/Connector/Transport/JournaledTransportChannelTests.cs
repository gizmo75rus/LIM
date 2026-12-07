using LIM.Connector.Core;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.Transport;

[Trait("Category", "Unit")]
public sealed class JournaledTransportChannelTests
{
    [Fact]
    public async Task Receive_DurableCaptureMustFinishBeforeBytesReachProtocol()
    {
        var inner = new TestTransportChannel();
        var captured = new TaskCompletionSource<IRawInstrumentData>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saved = new TaskCompletionSource<AcceptanceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forwarded = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.CaptureRawAsync(It.IsAny<IRawInstrumentData>(), It.IsAny<CancellationToken>()))
            .Callback<IRawInstrumentData, CancellationToken>((raw, _) => captured.TrySetResult(raw)).Returns(saved.Task);
        await using var channel = new JournaledTransportChannel(inner, data.Object, ConsumerInstrumentIds.Primary,
            InstrumentProfile.Miura, NullLogger.Instance);
        channel.DataReceived += (_, args) => forwarded.TrySetResult(args.Data.ToArray());
        inner.Connect();
        var bytes = new byte[] { 2, 0, 255, 13 };
        try
        {
            inner.ReceiveBytes(bytes);
            var raw = await captured.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.False(forwarded.Task.IsCompleted);
            Assert.Equal(bytes, raw.Payload);
            Assert.Equal(ConsumerInstrumentIds.Primary, raw.ConsumerInstrumentId);
            Assert.NotEqual(Guid.Empty, raw.SessionId);
            Assert.Equal(DataDirection.Received, raw.Direction);
            Assert.False(raw.IsWriteAttempt);
            saved.TrySetResult(AcceptanceStatus.Accepted);
            Assert.Equal(bytes, await forwarded.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally { saved.TrySetResult(AcceptanceStatus.Accepted); }
    }

    [Fact]
    public async Task Receive_JournalFailure_ClosesConnectionWithoutForwardingBytes()
    {
        var inner = new TestTransportChannel();
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inner.Disconnected += (_, _) => disconnected.TrySetResult();
        var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.CaptureRawAsync(It.IsAny<IRawInstrumentData>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("Disk full"));
        await using var channel = new JournaledTransportChannel(inner, data.Object, ConsumerInstrumentIds.Primary,
            InstrumentProfile.Miura, NullLogger.Instance);
        var forwarded = 0;
        channel.DataReceived += (_, _) => Interlocked.Increment(ref forwarded);
        inner.Connect(); inner.Receive("incoming");

        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.False(inner.IsConnected);
        Assert.Equal(0, Volatile.Read(ref forwarded));
        Assert.Empty(inner.SentBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Write_CapturePrecedesSocketWrite_StorageFailurePreventsSending(bool fail)
    {
        var inner = new TestTransportChannel();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.CaptureRawAsync(It.Is<IRawInstrumentData>(raw => raw.IsWriteAttempt &&
            raw.Direction == DataDirection.Sent && raw.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>()))
            .Returns<IRawInstrumentData, CancellationToken>((raw, _) =>
            {
                Assert.Empty(inner.SentBytes);
                Assert.Equal(new byte[] { 6 }, raw.Payload);
                return fail ? Task.FromException<AcceptanceStatus>(new IOException("Disk full")) : Task.FromResult(AcceptanceStatus.Accepted);
            });
        await using var channel = new JournaledTransportChannel(inner, data.Object, ConsumerInstrumentIds.Primary,
            InstrumentProfile.Miura, NullLogger.Instance);

        if (fail) await Assert.ThrowsAsync<IOException>(() => channel.WriteAsync(new byte[] { 6 }).AsTask());
        else await channel.WriteAsync(new byte[] { 6 });

        Assert.Equal(fail ? 0 : 1, inner.SentBytes.Count);
        data.VerifyAll();
    }
}
