using LIM.ApplicationCore.Dto;
using LIM.SharedKernel.BaseModels;
using LIM.SharedKernel.Interfaces;

namespace LIM.ApplicationCore.Contracts;

public interface ITestCatalogService : IService
{
    /// <summary>
    /// Получить справочник для списка (lookup)
    /// </summary>
    /// <param name="instrumentId">Идентификатор модели прибора</param>
    /// <returns></returns>
    Task<IEnumerable<GuidLookup>> GetLookup(int instrumentId);

    /// <summary>
    /// Получить детальную запись справочника
    /// </summary>
    /// <param name="id"></param>
    /// <returns></returns>
    Task<TestCatalogDetail> GetById(Guid id);

    /// <summary>
    /// Создать запись справочника
    /// </summary>
    /// <param name="instrumentId">Идентификатор модели прибора</param>
    /// <param name="name">Наименование теста</param>
    /// <param name="lisTestId">Идентификатор теста в ЛИС</param>
    /// <param name="misTestId">Идентификатор теста в МИС</param>
    /// <param name="code">Код теста в приборе</param>
    /// <param name="number">Номер теста в приборе</param>
    /// <returns></returns>
    Task<TestCatalogEntry> Create(int instrumentId, string name, string? lisTestId, string? misTestId, string? code = null, int? number = null);

    /// <summary>
    /// Обновить запись справочника
    /// </summary>
    /// <param name="id"></param>
    /// <param name="name"></param>
    /// <param name="lisTestId"></param>
    /// <param name="misTestId"></param>
    /// <param name="code"></param>
    /// <param name="number"></param>
    Task Update(Guid id, string name, string? lisTestId, string? misTestId, string? code = null, int? number = null);

    /// <summary>
    /// Удалить запись справочника
    /// </summary>
    /// <param name="id"></param>
    Task Delete(Guid id);
}
