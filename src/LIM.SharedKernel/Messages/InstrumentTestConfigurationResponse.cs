namespace LIM.SharedKernel.Messages;

/// <summary>Результат обработки запроса менеджером.</summary>
public sealed record InstrumentTestConfigurationResponse(Guid RequestId, Guid ConsumerInstrumentId,
    string Status, InstrumentTestConfiguration? Configuration, string? Error);
