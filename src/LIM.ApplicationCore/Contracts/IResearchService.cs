using LIM.ApplicationCore.Dto;
using LIM.SharedKernel.Interfaces;

namespace LIM.ApplicationCore.Contracts;

public interface IResearchService : IService
{
    /// <summary>
    /// Получить справочник для списка (lookup) по экземпляру прибора
    /// </summary>
    /// <param name="consumerInstrumentId">Идентификатор экземпляра прибора</param>
    /// <returns></returns>
    Task<IEnumerable<LIM.SharedKernel.BaseModels.Lookup>> GetLookup(Guid consumerInstrumentId);

    /// <summary>
    /// Получить детальную запись исследования
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<ResearchDetail> GetById(int id);

    /// <summary>
    /// Создать исследование (маппинг теста на экземпляр прибора)
    /// </summary>
    /// <param name="consumerInstrumentId">Идентификатор экземпляра прибора</param>
    /// <param name="testId">Идентификатор теста в мастер-справочнике</param>
    /// <param name="name">Наименование теста</param>
    /// <param name="lisTestId">Идентификатор теста в ЛИС</param>
    /// <param name="misTestId">Идентификатор теста в МИС</param>
    /// <param name="code">Код теста в приборе</param>
    /// <param name="number">Номер теста в приборе</param>
    /// <returns></returns>
    Task<ResearchEntry> Create(
        Guid consumerInstrumentId,
        Guid testId,
        string name,
        string? lisTestId = null,
        string? misTestId = null,
        string? code = null,
        int? number = null);

    /// <summary>
    /// Обновить исследование
    /// </summary>
    /// <param name="id"></param>
    /// <param name="name"></param>
    /// <param name="lisTestId"></param>
    /// <param name="misTestId"></param>
    /// <param name="code"></param>
    /// <param name="number"></param>
    Task Update(
        int id,
        string name,
        string? lisTestId = null,
        string? misTestId = null,
        string? code = null,
        int? number = null);

    /// <summary>
    /// Удалить исследование
    /// </summary>
    /// <param name="id"></param>
    Task Delete(int id);
}
