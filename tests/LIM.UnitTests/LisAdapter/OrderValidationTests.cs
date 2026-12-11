using LIM.LisAdapter.Application;
using LIM.SharedKernel.Enums;
using LIM.SharedKernel.Messages;

namespace LIM.UnitTests.LisAdapter;

[Trait("Category", "Unit")]
public sealed class OrderValidationTests
{
    internal static SubmitOrderRequest ValidRequest() => new(1, false, new OrderData
    {
        Id = Guid.NewGuid(), ConsumerInstrumentId = Guid.NewGuid(),
        Specimen = new SpecimenData { Barcode = "000123", BiomaterialType = BiomaterialType.Serum,
            CollectedAt = new DateTimeOffset(2026, 1, 15, 10, 30, 0, TimeSpan.FromHours(3)) },
        PatientContext = new PatientContextData(),
        Tests = new[] { new OrderedTestData { Id = Guid.NewGuid(), TestId = Guid.NewGuid() } }
    });

    [Fact]
    public void MissingCollectionTime_IsRejected()
    {
        var request = ValidRequest();
        request = request with { Order = request.Order with { Specimen = request.Order.Specimen with { CollectedAt = null } } };
        Assert.Contains(OrderValidation.Validate(request), error => error.Contains("забора"));
    }

    [Fact]
    public void LisTestIdentifierWithoutInternalId_IsAccepted()
    {
        var request = ValidRequest();
        var test = request.Order.Tests[0] with { TestId = Guid.Empty, LisTestId = "BIO-001" };
        request = request with { Order = request.Order with { Tests = new[] { test } } };
        Assert.Empty(OrderValidation.Validate(request));
    }

    [Fact]
    public void UnknownPatientDetailsAndLeadingZeroBarcode_AreAccepted()
    {
        var request = ValidRequest();
        Assert.Empty(OrderValidation.Validate(request));
        Assert.Equal("000123", request.Order.Specimen.Barcode);
    }

    [Fact]
    public void RepeatedTestCode_WithDistinctAssignments_IsAccepted()
    {
        var request = ValidRequest();
        var test = request.Order.Tests[0];
        request = request with { Order = request.Order with { Tests = new[] { test, test with { Id = Guid.NewGuid() } } } };
        Assert.Empty(OrderValidation.Validate(request));
    }

    [Fact]
    public void DuplicateAssignmentIds_AreRejected()
    {
        var request = ValidRequest();
        request = request with { Order = request.Order with { Tests = new[] { request.Order.Tests[0], request.Order.Tests[0] } } };
        Assert.NotEmpty(OrderValidation.Validate(request));
    }

    [Theory]
    [InlineData(-1, AgeUnit.Days)]
    [InlineData(1, AgeUnit.Unknown)]
    public void InvalidAge_IsRejected(int value, AgeUnit unit)
    {
        var request = ValidRequest();
        request = request with { Order = request.Order with
        {
            PatientContext = new PatientContextData
            {
                Age = new PatientAgeData { Value = value, Unit = unit, AsOf = DateTimeOffset.UtcNow }
            }
        } };
        Assert.NotEmpty(OrderValidation.Validate(request));
    }

    [Fact]
    public void NewbornZeroHours_IsAccepted()
    {
        var request = ValidRequest();
        request = request with { Order = request.Order with
        {
            PatientContext = new PatientContextData
            {
                Age = new PatientAgeData { Value = 0, Unit = AgeUnit.Hours, AsOf = DateTimeOffset.UtcNow }
            }
        } };
        Assert.Empty(OrderValidation.Validate(request));
    }
}
