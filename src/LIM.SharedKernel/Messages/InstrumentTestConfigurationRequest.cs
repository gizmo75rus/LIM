namespace LIM.SharedKernel.Messages;

/// <summary>Запрос текущей конфигурации или её изменения через шлюз.</summary>
public sealed record InstrumentTestConfigurationRequest(Guid Id, Guid ConsumerInstrumentId,
    UpdateInstrumentTestConfiguration? Update);
