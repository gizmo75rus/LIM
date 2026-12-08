using LIM.ApplicationCore.Models;
using LIM.SharedKernel.Contracts;

namespace LIM.UnitTests.ApplicationCore;

/// <summary>
/// Тестирование маппинга Research как IInstrumentTestMapping.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ResearchMappingTests
{
    [Fact]
    public void InstrumentTestCode_ReturnsCode_WhenNotNull()
    {
        // Arrange
        var research = new Research { Code = "GLU" };

        // Act
        var mapping = (IInstrumentTestMapping)research;
        var code = mapping.InstrumentTestCode;

        // Assert
        Assert.Equal("GLU", code);
    }

    [Fact]
    public void InstrumentTestCode_ReturnsEmpty_WhenCodeIsNull()
    {
        // Arrange
        var research = new Research { Code = null };

        // Act
        var mapping = (IInstrumentTestMapping)research;
        var code = mapping.InstrumentTestCode;

        // Assert
        Assert.Equal(string.Empty, code);
    }

    [Fact]
    public void InstrumentAssayNumber_ReturnsNumberAsString_WhenNotNull()
    {
        // Arrange
        var research = new Research { Number = 42 };

        // Act
        var mapping = (IInstrumentTestMapping)research;
        var number = mapping.InstrumentAssayNumber;

        // Assert
        Assert.Equal("42", number);
    }

    [Fact]
    public void InstrumentAssayNumber_ReturnsNull_WhenNumberIsNull()
    {
        // Arrange
        var research = new Research { Number = null };

        // Act
        var mapping = (IInstrumentTestMapping)research;
        var number = mapping.InstrumentAssayNumber;

        // Assert
        Assert.Null(number);
    }

    [Fact]
    public void ConsumerInstrumentId_AndTestId_AreSettable()
    {
        // Arrange
        var consumerInstrumentId = Guid.NewGuid();
        var testId = Guid.NewGuid();
        var research = new Research
        {
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = testId
        };

        // Act
        var mapping = (IInstrumentTestMapping)research;

        // Assert
        Assert.Equal(consumerInstrumentId, mapping.ConsumerInstrumentId);
        Assert.Equal(testId, mapping.TestId);
    }

    [Fact]
    public void ResearchImplementsIInstrumentTestMapping()
    {
        // Arrange & Act
        var research = new Research();
        var mapping = research as IInstrumentTestMapping;

        // Assert
        Assert.NotNull(mapping);
    }
}
