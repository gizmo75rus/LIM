using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Contracts;

/// <summary>Фрагмент транспортного обмена, не обязательно полное сообщение протокола.</summary>
public interface IRawInstrumentData : IVersionedMessage
{
    Guid Id { get; }
    Guid ConsumerInstrumentId { get; }
    Guid SessionId { get; }
    InstrumentProfile? Profile { get; }
    long SequenceNumber { get; }
    DateTimeOffset CapturedAt { get; }
    DataDirection Direction { get; }
    bool IsWriteAttempt { get; }
    ReadOnlyMemory<byte> Payload { get; }
}
