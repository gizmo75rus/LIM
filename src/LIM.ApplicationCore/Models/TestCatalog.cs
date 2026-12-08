using LIM.ApplicationCore.BaseObjects;

namespace LIM.ApplicationCore.Models;

/// <summary>
/// Мастер-справочник анализов на уровне модели прибора
/// </summary>
public class TestCatalog : JournaledEntity<Guid>
{
    /// <summary>
    /// Идентификатор модели прибора
    /// </summary>
    public int InstrumentId { get; set; }

    /// <summary>
    /// Наименование теста
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Идентификатор теста в ЛИС
    /// </summary>
    public string? LisTestId { get; set; }

    /// <summary>
    /// Идентификатор теста в МИС
    /// </summary>
    public string? MisTestId { get; set; }

    /// <summary>
    /// Код теста в приборе (значение по умолчанию для Research)
    /// </summary>
    public string? Code { get; set; }

    /// <summary>
    /// Номер теста в приборе (значение по умолчанию для Research)
    /// </summary>
    public int? Number { get; set; }

    /// <summary>
    /// Модель прибора
    /// </summary>
    public Instrument? Instrument { get; set; }
}
