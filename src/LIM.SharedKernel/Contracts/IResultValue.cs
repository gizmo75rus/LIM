namespace LIM.SharedKernel.Contracts;

public interface IResultValue
{
    string? RawValue { get; }
    decimal? NumericValue { get; }
    string? Unit { get; }
}

public interface IResultFlag
{
    string? Code { get; }
    string? Description { get; }
}
