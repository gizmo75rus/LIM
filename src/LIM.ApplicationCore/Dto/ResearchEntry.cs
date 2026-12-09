using LIM.ApplicationCore.Models;

namespace LIM.ApplicationCore.Dto;

public record ResearchEntry(
    int Id,
    Guid ConsumerInstrumentId,
    Guid TestId,
    string? Name,
    string? LisTestId,
    string? MisTestId,
    string? Code)
{
    public static ResearchEntry Map(Research research)
    {
        return new ResearchEntry(
            research.Id,
            research.ConsumerInstrumentId,
            research.TestId,
            research.Name,
            research.LisTestId,
            research.MisTestId,
            research.Code);
    }
}
