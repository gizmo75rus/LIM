using LIM.ApplicationCore.BaseObjects;
using LIM.ApplicationCore.Enums;
using LIM.SharedKernel.Contracts;

namespace LIM.ApplicationCore.Models;

/// <summary>
/// Исследование, выполняемое инструментом (персональный справочник на уровне ConsumerInstrument)
/// Реализует IInstrumentTestMapping для связи с кодами конкретного анализатора.
/// </summary>
public class Research : JournaledEntity<int>, IInstrumentTestMapping
{
    /// <summary>Тест доступен для назначения на этом приборе.</summary>
    public bool IsEnabled { get; set; } = true;
    /// <summary>
    /// Идентификатор экземпляра прибора (простой FK, не navigation)
    /// </summary>
    public Guid ConsumerInstrumentId { get; set; }

    /// <summary>
    /// Идентификатор теста в мастере-справочнике
    /// </summary>
    public Guid TestId { get; set; }

    /// <summary>
    /// Тип биоматериала
    /// </summary>
    public Biomaterial? Biomaterial { get; set; }
    
    /// <summary>
    /// Номер теста в приборе
    /// </summary>
    public int? Number { get; set; }
    
    /// <summary>
    /// Код теста в приборе
    /// </summary>
    public string? Code { get; set; }
    
    /// <summary>
    /// Идентификатор теста в ЛИС
    /// </summary>
    public string? LisTestId { get; set; }
    
    /// <summary>
    /// Идентификатор теста в МИС
    /// </summary>
    public string? MisTestId { get; set; }
    
    /// <summary>
    /// Наименование теста
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Экземпляр прибора
    /// </summary>
    public ConsumerInstrument? ConsumerDevice { get; set; }

    /// <summary>
    /// Мастер-справочник анализов
    /// </summary>
    public TestCatalog? TestCatalog { get; set; }

    /// <inheritdoc />
    string IInstrumentTestMapping.InstrumentTestCode => Code ?? string.Empty;

    /// <inheritdoc />
    string? IInstrumentTestMapping.InstrumentAssayNumber => Number?.ToString();
}
