namespace LIM.SharedKernel.Messages;

/// <summary>Код анализатора и идентификаторы клиники для одного теста каталога.</summary>
public sealed record InstrumentTestConfigurationItem(Guid TestId, string Name, string? InstrumentTestCode,
    int? InstrumentAssayNumber, string? LisTestId, string? MisTestId, bool IsEnabled);
