namespace LIM.SharedKernel.Contracts;

/// <summary>
/// Конфигурация коннектора для конкретного установленного прибора.
/// </summary>
/// <remarks>
/// Используется для передачи настроек от менеджмента к хосту через Rebus.
/// Конкретные протокольные параметры (ASTM timeouts и т.п.) задаются
/// в менеджменте по умолчанию или наследуются из справочника моделей.
/// </remarks>
public interface IConnectorConfiguration
{
    /// <summary>Идентификатор установленного прибора (ConsumerInstrument.Id).</summary>
    Guid ConsumerInstrumentId { get; }

    /// <summary>Профиль прибора (протокол).</summary>
    Enums.InstrumentProfile Profile { get; }

    /// <summary>Системное имя LIS (системный адрес ASTM).</summary>
    string SystemName { get; }

    /// <summary>Имя анализатора (анализаторский адрес ASTM).</summary>
    string AnalyzerName { get; }

    /// <summary>Режим TCP-соединения.</summary>
    Enums.TransportMode TransportMode { get; }

    /// <summary>Адрес прибора для подключения.</summary>
    string HostAddress { get; }

    /// <summary>Порт прибора.</summary>
    int Port { get; }

    /// <summary>Интервал экспорта результатов (для Metascan).</summary>
    TimeSpan ExportInterval { get; }
}
