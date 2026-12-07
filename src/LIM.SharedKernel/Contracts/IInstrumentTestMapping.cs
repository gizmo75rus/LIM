namespace LIM.SharedKernel.Contracts;

/// <summary>Сопоставление анализа LIM с кодом конкретного экземпляра анализатора.</summary>
public interface IInstrumentTestMapping
{
    Guid ConsumerInstrumentId { get; }
    Guid TestId { get; }

    /// <summary>Код теста, настроенный на анализаторе.</summary>
    string InstrumentTestCode { get; }
    string? InstrumentAssayNumber { get; }
}
