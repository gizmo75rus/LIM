namespace LIM.SharedKernel.Messages;

/// <summary>Полный набор тестов и версия, на основе которой он изменён.</summary>
public sealed record UpdateInstrumentTestConfiguration(Guid Version, IReadOnlyList<InstrumentTestConfigurationItem> Tests);
