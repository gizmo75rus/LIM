using LIM.Connector.Models;

namespace LIM.Connector.Abstraction;

/// <summary>Implemented by the application integrating the connector with a LIS. No database dependency is required.</summary>
/// <remarks>
/// Calls for one connector are sequential. Return an empty collection when no assignments exist;
/// throw on storage errors so HL7 can return AE. Implementations must tolerate retransmissions and
/// make their own persistence operations atomic. Separate connectors may call a shared implementation concurrently.
/// </remarks>
public interface IInstrumentDataService
{
    /// <summary>Returns orders assigned to the instrument, optionally restricted to an exact barcode. Null selects all barcodes.</summary>
    IReadOnlyList<Order> GetOrders(int instrumentId, string? barcode = null);
    bool LinkOrder(Order order);
    /// <summary>Persist each accepted logical record atomically; records of a message share MessageId and increasing RecordNumber.</summary>
    void SaveCheckpoint(int instrumentId, MessageCheckpoint checkpoint);
    IReadOnlyList<TaskResult> GetResultsForExport(int instrumentId);
    void MarkExported(int instrumentId, IReadOnlyCollection<int> resultIds);
    void SaveMessage(int instrumentId, string remoteAddress, string rawMessage);
    void SaveResult(int instrumentId, InstrumentResult result);
    void SaveQualityControl(int instrumentId, QualityControlResult result);
}
