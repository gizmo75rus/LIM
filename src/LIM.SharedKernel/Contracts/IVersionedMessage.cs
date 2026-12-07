namespace LIM.SharedKernel.Contracts;

public interface IVersionedMessage
{
    int SchemaVersion { get; }
}
