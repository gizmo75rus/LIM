using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;
using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

public sealed class RawInstrumentData : RebusMessage, IRawInstrumentData
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public Guid SessionId { get; set; }
    public InstrumentProfile? Profile { get; set; }
    public long SequenceNumber { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
    public DataDirection Direction { get; set; }
    public bool IsWriteAttempt { get; set; }
    public byte[] Payload { get; set; } = Array.Empty<byte>();
    ReadOnlyMemory<byte> IRawInstrumentData.Payload => Payload;
}
