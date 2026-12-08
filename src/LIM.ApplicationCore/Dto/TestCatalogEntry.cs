using LIM.ApplicationCore.Models;

namespace LIM.ApplicationCore.Dto;

public record TestCatalogEntry(Guid Id, int InstrumentId, string? Name, string? LisTestId, string? MisTestId, string? Code, int? Number)
{
    public static TestCatalogEntry Map(TestCatalog testCatalog)
    {
        return new TestCatalogEntry(
            testCatalog.Id,
            testCatalog.InstrumentId,
            testCatalog.Name,
            testCatalog.LisTestId,
            testCatalog.MisTestId,
            testCatalog.Code,
            testCatalog.Number);
    }
}
