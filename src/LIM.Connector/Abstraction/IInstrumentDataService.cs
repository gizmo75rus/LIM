using LIM.Connector.Models;

namespace LIM.Connector.Abstraction;

/// <summary>Implemented by the application integrating the connector with a LIS. No database dependency is required.</summary>
/// <remarks>
/// Calls for one connector are sequential. Return an empty collection when no assignments exist;
/// throw on storage errors so HL7 can return AE. Implementations must tolerate retransmissions and
/// make their own persistence operations atomic. Separate connectors may call a shared implementation concurrently.
/// ConsumerInstrumentId identifies the installed instrument (ConsumerInstrument.Id), not the equipment model.
/// </remarks>
public interface IInstrumentDataService
{
    /// <summary>Returns orders assigned to the installed instrument, optionally restricted to an exact barcode. Null selects all its barcodes.</summary>
    IReadOnlyList<Order> GetOrders(Guid consumerInstrumentId, string? barcode = null);
    bool LinkOrder(Order order);
    /// <summary>Persist each accepted logical record atomically; records of a message share MessageId and increasing RecordNumber.</summary>
    void SaveCheckpoint(Guid consumerInstrumentId, MessageCheckpoint checkpoint);
    IReadOnlyList<TaskResult> GetResultsForExport(Guid consumerInstrumentId);
    void MarkExported(Guid consumerInstrumentId, IReadOnlyCollection<int> resultIds);
    void SaveMessage(Guid consumerInstrumentId, string remoteAddress, string rawMessage);
    void SaveResult(Guid consumerInstrumentId, InstrumentResult result);
    void SaveQualityControl(Guid consumerInstrumentId, QualityControlResult result);
}
