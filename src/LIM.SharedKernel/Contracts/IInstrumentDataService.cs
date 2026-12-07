namespace LIM.SharedKernel.Contracts;

/// <summary>Единая граница интеграции. Успешный приём означает долговечное сохранение.
/// Ошибки хранения пробрасываются; повторы с тем же ID идемпотентны.
/// Реализация допускает одновременные вызовы от разных приборов, а также параллельный
/// захват транспорта и обработку логических сообщений одного прибора.</summary>
public interface IInstrumentDataService
{
    Task<IOrderQueryResult> GetOrdersAsync(Guid consumerInstrumentId, string? barcode = null, CancellationToken cancellationToken = default);
    Task<AcceptanceStatus> AcceptOrderAsync(IReceivedOrder order, CancellationToken cancellationToken = default);
    Task<AcceptanceStatus> SaveRecordAsync(IProtocolRecord record, CancellationToken cancellationToken = default);
    Task<AcceptanceStatus> SaveMessageAsync(IReceivedInstrumentMessage message, CancellationToken cancellationToken = default);
    Task<AcceptanceStatus> AcceptResultAsync(IReceivedTestResult result, CancellationToken cancellationToken = default);
    Task<AcceptanceStatus> AcceptQualityControlAsync(IReceivedQualityControlResult result, CancellationToken cancellationToken = default);
    Task<AcceptanceStatus> CaptureRawAsync(IRawInstrumentData data, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<IExportResult>> GetExportResultsAsync(Guid consumerInstrumentId, CancellationToken cancellationToken = default);
    Task CompleteExportAsync(Guid consumerInstrumentId, IReadOnlyCollection<Guid> resultIds, CancellationToken cancellationToken = default);
}
