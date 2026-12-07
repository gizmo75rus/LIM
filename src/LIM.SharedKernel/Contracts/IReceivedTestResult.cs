namespace LIM.SharedKernel.Contracts;

public interface IReceivedTestResult : IReceivedResult
{
    string? Barcode { get; }
}
