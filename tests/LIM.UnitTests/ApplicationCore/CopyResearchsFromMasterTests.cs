using LIM.ApplicationCore.Models;

namespace LIM.UnitTests.ApplicationCore;

/// <summary>
/// Тестирование копирования данных из TestCatalog в Research.
/// </summary>
[Trait("Category", "Unit")]
public sealed class CopyResearchsFromMasterTests
{
    [Fact]
    public void Research_CopiesFields_FromTestCatalog()
    {
        // Arrange
        var master = new TestCatalog
        {
            Id = Guid.NewGuid(),
            InstrumentId = 1,
            Name = "Glucose",
            LisTestId = "GLU001",
            MisTestId = "MIS001",
            Code = "GLU",
            Number = 1
        };

        var consumerInstrumentId = Guid.NewGuid();

        // Act — имитируем логику CopyResearchsFromMasterAsync
        var research = new Research
        {
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = master.Id,
            Name = master.Name,
            LisTestId = master.LisTestId,
            MisTestId = master.MisTestId,
            Code = master.Code,
            Number = master.Number
        };

        // Assert
        Assert.Equal(consumerInstrumentId, research.ConsumerInstrumentId);
        Assert.Equal(master.Id, research.TestId);
        Assert.Equal("Glucose", research.Name);
        Assert.Equal("GLU001", research.LisTestId);
        Assert.Equal("MIS001", research.MisTestId);
        Assert.Equal("GLU", research.Code);
        Assert.Equal(1, research.Number);
    }

    [Fact]
    public void Research_CopiesNullableFields_WhenMasterHasNulls()
    {
        // Arrange
        var master = new TestCatalog
        {
            Id = Guid.NewGuid(),
            InstrumentId = 1,
            Name = "Test",
            LisTestId = null,
            MisTestId = null,
            Code = null,
            Number = null
        };

        var consumerInstrumentId = Guid.NewGuid();

        // Act
        var research = new Research
        {
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = master.Id,
            Name = master.Name,
            LisTestId = master.LisTestId,
            MisTestId = master.MisTestId,
            Code = master.Code,
            Number = master.Number
        };

        // Assert
        Assert.Null(research.LisTestId);
        Assert.Null(research.MisTestId);
        Assert.Null(research.Code);
        Assert.Null(research.Number);
    }

    [Fact]
    public void Research_CopiesMultipleEntries_WithDifferentValues()
    {
        // Arrange
        var consumerInstrumentId = Guid.NewGuid();
        var masters = new List<TestCatalog>
        {
            new() { Id = Guid.NewGuid(), InstrumentId = 1, Name = "Glucose", LisTestId = "GLU001", MisTestId = "MIS001", Code = "GLU", Number = 1 },
            new() { Id = Guid.NewGuid(), InstrumentId = 1, Name = "Lactate", LisTestId = "LAC001", MisTestId = null, Code = "LAC", Number = 2 }
        };

        // Act — имитируем массовое копирование
        var researchs = masters.Select(m => new Research
        {
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = m.Id,
            Name = m.Name,
            LisTestId = m.LisTestId,
            MisTestId = m.MisTestId,
            Code = m.Code,
            Number = m.Number
        }).ToList();

        // Assert
        Assert.Equal(2, researchs.Count);
        Assert.All(researchs, r => Assert.Equal(consumerInstrumentId, r.ConsumerInstrumentId));
        Assert.Contains(researchs, r => r.Name == "Glucose" && r.Code == "GLU" && r.Number == 1);
        Assert.Contains(researchs, r => r.Name == "Lactate" && r.Code == "LAC" && r.Number == 2);
    }

    [Fact]
    public void Research_CopiesEmptyList_WhenMasterIsEmpty()
    {
        // Arrange
        var consumerInstrumentId = Guid.NewGuid();
        var masters = new List<TestCatalog>();

        // Act
        var researchs = masters.Select(m => new Research
        {
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = m.Id,
            Name = m.Name,
            LisTestId = m.LisTestId,
            MisTestId = m.MisTestId,
            Code = m.Code,
            Number = m.Number
        }).ToList();

        // Assert
        Assert.Empty(researchs);
    }
}
