namespace LIM.SharedKernel.Contracts;

public interface IReceivedQualityControlResult : IReceivedResult
{
    string? Barcode { get; }
    string? ControlMaterialCode { get; }
    string? ControlMaterialName { get; }
    string? LotNumber { get; }
    string? ControlLevel { get; }
    decimal? TargetMean { get; }
    decimal? TargetStandardDeviation { get; }
    string? TargetMeanRaw { get; }
    string? TargetStandardDeviationRaw { get; }
    string? Rule { get; }
}
