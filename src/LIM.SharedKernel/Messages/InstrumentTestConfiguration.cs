namespace LIM.SharedKernel.Messages;

/// <summary>Подтверждённая менеджером конфигурация тестов установленного прибора.</summary>
public sealed record InstrumentTestConfiguration(Guid ConsumerInstrumentId, Guid Version,
    IReadOnlyList<InstrumentTestConfigurationItem> Tests);
