using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Contracts;

/// <summary>Фрагмент транспортного обмена, не обязательно полное сообщение протокола.</summary>
public interface IRawInstrumentData
{
    Guid Id { get; }
    Guid ConsumerInstrumentId { get; }
    Guid SessionId { get; }
    long SequenceNumber { get; }
    DateTimeOffset CapturedAt { get; }
    DataDirection Direction { get; }
    ReadOnlyMemory<byte> Payload { get; }
}
