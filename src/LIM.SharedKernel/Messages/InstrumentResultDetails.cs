using LIM.SharedKernel.Contracts;

namespace LIM.SharedKernel.Messages;

public sealed record InstrumentCommentData(string Source, string Text, string Type) : IInstrumentComment;

public sealed record InstrumentResultDetails : IInstrumentResultDetails
{
    public string Status { get; init; } = "";
    public string DilutionFactor { get; init; } = "";
    public string ManualDilution { get; init; } = "";
    public string SampleType { get; init; } = "";
    public string PatientType { get; init; } = "";
    public string Rack { get; init; } = "";
    public string Position { get; init; } = "";
    public string OperatorId { get; init; } = "";
    public string AnalyzerId { get; init; } = "";
    public IReadOnlyList<InstrumentCommentData> Comments { get; init; } = Array.Empty<InstrumentCommentData>();
    IReadOnlyList<IInstrumentComment> IInstrumentResultDetails.Comments => Comments;
}
