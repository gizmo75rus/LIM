using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;

namespace LIM.ConnectorHost.Connectors;

/// <summary>
/// Интерфейс управления жизненным циклом коннекторов.
/// </summary>
public interface IConnectorManager
{
    /// <summary>
    /// Применяет список конфигураций: добавляет новые, обновляет изменённые, удаляет отсутствующие.
    /// </summary>
    Task ApplyConfigurationsAsync(IReadOnlyList<IConnectorConfiguration> configurations);

    /// <summary>
    /// Останавливает и удаляет коннектор для указанного прибора.
    /// </summary>
    Task RemoveInstrumentAsync(Guid consumerInstrumentId);

    /// <summary>
    /// Перезапускает коннектор для указанного прибора с текущей конфигурацией.
    /// </summary>
    Task RestartInstrumentAsync(Guid consumerInstrumentId);

    /// <summary>
    /// Возвращает словарь всех активных экземпляров коннекторов.
    /// </summary>
    IReadOnlyDictionary<Guid, ConnectorInstance> GetInstances();

    /// <summary>
    /// Формирует отчёт о состоянии хоста.
    /// </summary>
    IHostStatus GetHostStatus();
}
