using LIM.ApplicationCore.Dto;
using LIM.ApplicationCore.Models;

namespace LIM.UnitTests.ApplicationCore;

/// <summary>
/// Тестирование DTO-маппинга TestCatalog.
/// </summary>
[Trait("Category", "Unit")]
public sealed class TestCatalogDtoMappingTests
{
    [Fact]
    public void TestCatalogEntry_Map_IncludesAllFields()
    {
        // Arrange
        var id = Guid.NewGuid();
        var instrumentId = 1;
        var testCatalog = new TestCatalog
        {
            Id = id,
            InstrumentId = instrumentId,
            Name = "Glucose",
            LisTestId = "GLU001",
            MisTestId = "MIS001",
            Code = "GLU",
            Number = 1
        };

        // Act
        var entry = TestCatalogEntry.Map(testCatalog);

        // Assert
        Assert.Equal(id, entry.Id);
        Assert.Equal(instrumentId, entry.InstrumentId);
        Assert.Equal("Glucose", entry.Name);
        Assert.Equal("GLU001", entry.LisTestId);
        Assert.Equal("MIS001", entry.MisTestId);
        Assert.Equal("GLU", entry.Code);
        Assert.Equal(1, entry.Number);
    }

    [Fact]
    public void TestCatalogEntry_Map_HandlesNullOptionalFields()
    {
        // Arrange
        var id = Guid.NewGuid();
        var testCatalog = new TestCatalog
        {
            Id = id,
            InstrumentId = 1,
            Name = "Test",
            LisTestId = null,
            MisTestId = null,
            Code = null,
            Number = null
        };

        // Act
        var entry = TestCatalogEntry.Map(testCatalog);

        // Assert
        Assert.Equal(id, entry.Id);
        Assert.Null(entry.LisTestId);
        Assert.Null(entry.MisTestId);
        Assert.Null(entry.Code);
        Assert.Null(entry.Number);
    }

    [Fact]
    public void TestCatalogDetail_Map_IncludesAllFields()
    {
        // Arrange
        var id = Guid.NewGuid();
        var instrumentId = 1;
        var createdAt = DateTime.UtcNow;
        var testCatalog = new TestCatalog
        {
            Id = id,
            InstrumentId = instrumentId,
            Name = "Glucose",
            LisTestId = "GLU001",
            MisTestId = "MIS001",
            Code = "GLU",
            Number = 1,
            Instrument = new Instrument { Model = "ModelX", Manufacturer = new Manufacturer { Name = "MfgY" } },
            CreatedAt = createdAt,
            CreatedBy = "admin"
        };

        // Act
        var detail = TestCatalogDetail.Map(testCatalog);

        // Assert
        Assert.Equal(id, detail.Id);
        Assert.Equal(instrumentId, detail.InstrumentId);
        Assert.Equal("MfgY ModelX", detail.InstrumentName);
        Assert.Equal("Glucose", detail.Name);
        Assert.Equal("GLU001", detail.LisTestId);
        Assert.Equal("MIS001", detail.MisTestId);
        Assert.Equal("GLU", detail.Code);
        Assert.Equal(1, detail.Number);
        Assert.Equal(createdAt, detail.CreatedAt);
        Assert.Equal("admin", detail.CreatedBy);
    }

    [Fact]
    public void TestCatalogDetail_Map_HandlesNullInstrument()
    {
        // Arrange
        var id = Guid.NewGuid();
        var testCatalog = new TestCatalog
        {
            Id = id,
            InstrumentId = 1,
            Name = "Test",
            LisTestId = null,
            MisTestId = null,
            Code = null,
            Number = null,
            Instrument = null,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "system"
        };

        // Act
        var detail = TestCatalogDetail.Map(testCatalog);

        // Assert
        Assert.Equal(id, detail.Id);
        Assert.Null(detail.InstrumentName);
        Assert.Null(detail.Code);
        Assert.Null(detail.Number);
    }
}
