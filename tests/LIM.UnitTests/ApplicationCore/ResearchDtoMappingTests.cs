using LIM.ApplicationCore.Dto;
using LIM.ApplicationCore.Models;

namespace LIM.UnitTests.ApplicationCore;

/// <summary>
/// Тестирование DTO-маппинга Research.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ResearchDtoMappingTests
{
    [Fact]
    public void ResearchEntry_Map_IncludesAllFields()
    {
        // Arrange
        var id = 1;
        var consumerInstrumentId = Guid.NewGuid();
        var testId = Guid.NewGuid();
        var research = new Research
        {
            Id = id,
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = testId,
            Name = "Glucose",
            LisTestId = "GLU001",
            MisTestId = "MIS001",
            Code = "GLU"
        };

        // Act
        var entry = ResearchEntry.Map(research);

        // Assert
        Assert.Equal(id, entry.Id);
        Assert.Equal(consumerInstrumentId, entry.ConsumerInstrumentId);
        Assert.Equal(testId, entry.TestId);
        Assert.Equal("Glucose", entry.Name);
        Assert.Equal("GLU001", entry.LisTestId);
        Assert.Equal("MIS001", entry.MisTestId);
        Assert.Equal("GLU", entry.Code);
    }

    [Fact]
    public void ResearchEntry_Map_HandlesNullOptionalFields()
    {
        // Arrange
        var id = 1;
        var consumerInstrumentId = Guid.NewGuid();
        var testId = Guid.NewGuid();
        var research = new Research
        {
            Id = id,
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = testId,
            Name = "Test",
            LisTestId = null,
            MisTestId = null,
            Code = null
        };

        // Act
        var entry = ResearchEntry.Map(research);

        // Assert
        Assert.Equal(id, entry.Id);
        Assert.Null(entry.LisTestId);
        Assert.Null(entry.MisTestId);
        Assert.Null(entry.Code);
    }

    [Fact]
    public void ResearchDetail_Map_IncludesAllFields()
    {
        // Arrange
        var id = 1;
        var consumerInstrumentId = Guid.NewGuid();
        var testId = Guid.NewGuid();
        var createdAt = DateTime.UtcNow;
        var research = new Research
        {
            Id = id,
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = testId,
            Name = "Glucose",
            LisTestId = "GLU001",
            MisTestId = "MIS001",
            Code = "GLU",
            Number = 1,
            ConsumerDevice = new ConsumerInstrument { Consumer = new Consumer { Name = "Lab" }, Instrument = new Instrument { Model = "Lab-001" } },
            TestCatalog = new TestCatalog { Name = "Glucose Master" },
            CreatedAt = createdAt,
            CreatedBy = "admin"
        };

        // Act
        var detail = ResearchDetail.Map(research);

        // Assert
        Assert.Equal(id, detail.Id);
        Assert.Equal(consumerInstrumentId, detail.ConsumerInstrumentId);
        Assert.Equal("Consumer: 'Lab', Instrument:' Lab-001', endpoint: ':0'", detail.ConsumerInstrumentName);
        Assert.Equal(testId, detail.TestId);
        Assert.Equal("Glucose Master", detail.TestName);
        Assert.Equal("Glucose", detail.Name);
        Assert.Equal("GLU001", detail.LisTestId);
        Assert.Equal("MIS001", detail.MisTestId);
        Assert.Equal("GLU", detail.Code);
        Assert.Equal(1, detail.Number);
        Assert.Equal(createdAt, detail.CreatedAt);
        Assert.Equal("admin", detail.CreatedBy);
    }

    [Fact]
    public void ResearchDetail_Map_HandlesNullConsumerDevice()
    {
        // Arrange
        var id = 1;
        var testId = Guid.NewGuid();
        var research = new Research
        {
            Id = id,
            ConsumerInstrumentId = Guid.NewGuid(),
            TestId = testId,
            Name = "Test",
            LisTestId = null,
            MisTestId = null,
            Code = null,
            Number = null,
            ConsumerDevice = null,
            TestCatalog = new TestCatalog { Name = "Master" },
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "system"
        };

        // Act
        var detail = ResearchDetail.Map(research);

        // Assert
        Assert.Equal(id, detail.Id);
        Assert.Null(detail.ConsumerInstrumentName);
        Assert.Null(detail.LisTestId);
        Assert.Null(detail.MisTestId);
        Assert.Null(detail.Code);
        Assert.Null(detail.Number);
    }

    [Fact]
    public void ResearchDetail_Map_HandlesNullTestCatalog()
    {
        // Arrange
        var id = 1;
        var consumerInstrumentId = Guid.NewGuid();
        var research = new Research
        {
            Id = id,
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = Guid.NewGuid(),
            Name = "Test",
            LisTestId = null,
            MisTestId = null,
            Code = null,
            Number = null,
            ConsumerDevice = new ConsumerInstrument { Consumer = new Consumer { Name = "Lab" }, Instrument = new Instrument { Model = "Lab-001" } },
            TestCatalog = null,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "system"
        };

        // Act
        var detail = ResearchDetail.Map(research);

        // Assert
        Assert.Equal(id, detail.Id);
        Assert.Null(detail.TestName);
    }
}
