using LIM.ApplicationCore.Models;

namespace LIM.ApplicationCore.Dto;

public record TestCatalogDetail(
    Guid Id,
    int InstrumentId,
    string? InstrumentName,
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
    public static TestCatalogDetail Map(TestCatalog testCatalog)
    {
        return new TestCatalogDetail(
            Id: testCatalog.Id,
            InstrumentId: testCatalog.InstrumentId,
            InstrumentName: testCatalog.Instrument?.LookupName,
            Name: testCatalog.Name,
            LisTestId: testCatalog.LisTestId,
            MisTestId: testCatalog.MisTestId,
            Code: testCatalog.Code,
            Number: testCatalog.Number,
            CreatedAt: testCatalog.CreatedAt,
            CreatedBy: testCatalog.CreatedBy,
            UpdatedAt: testCatalog.UpdatedAt,
            UpdatedBy: testCatalog.UpdatedBy);
    }
}
