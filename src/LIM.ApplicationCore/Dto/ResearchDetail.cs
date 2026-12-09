using LIM.ApplicationCore.Models;

namespace LIM.ApplicationCore.Dto;

public record ResearchDetail(
    int Id,
    Guid ConsumerInstrumentId,
    string? ConsumerInstrumentName,
    Guid TestId,
    string? TestName,
    string? Name,
    string? LisTestId,
    string? MisTestId,
    string? Code,
    int? Number,
    DateTime CreatedAt,
    string? CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy)
{
    public static ResearchDetail Map(Research research)
    {
        return new ResearchDetail(
            Id: research.Id,
            ConsumerInstrumentId: research.ConsumerInstrumentId,
            ConsumerInstrumentName: research.ConsumerDevice?.LookupName,
            TestId: research.TestId,
            TestName: research.TestCatalog?.Name,
            Name: research.Name,
            LisTestId: research.LisTestId,
            MisTestId: research.MisTestId,
            Code: research.Code,
            Number: research.Number,
            CreatedAt: research.CreatedAt,
            CreatedBy: research.CreatedBy,
            UpdatedAt: research.UpdatedAt,
            UpdatedBy: research.UpdatedBy);
    }
}
