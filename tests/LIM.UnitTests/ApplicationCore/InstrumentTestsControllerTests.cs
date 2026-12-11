using LIM.ApplicationCore.Models;
using LIM.Infrastructure.Data;
using LIM.SharedKernel.Interfaces;
using LIM.SharedKernel.Messages;
using LIM.WebApp.Controllers.v1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.ApplicationCore;

[Trait("Category", "Unit")]
public sealed class InstrumentTestsControllerTests
{
    [Fact]
    public async Task Put_ChangesMapping_DisablesOmittedTestsAndRejectsStaleVersion()
    {
        await using var db = CreateContext();
        var instrumentId = Guid.NewGuid();
        var version = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        db.ConsumerInstruments.Add(new ConsumerInstrument { Id = instrumentId, InstrumentId = 1, TestConfigurationVersion = version });
        db.TestCatalogs.AddRange(new TestCatalog { Id = firstId, InstrumentId = 1, Name = "Glucose" },
            new TestCatalog { Id = secondId, InstrumentId = 1, Name = "Other" });
        db.Researches.AddRange(new Research { ConsumerInstrumentId = instrumentId, TestId = firstId, Name = "Glucose", Code = "OLD" },
            new Research { ConsumerInstrumentId = instrumentId, TestId = secondId, Name = "Other", Code = "ALT" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var controller = new InstrumentTestsController(db);
        var request = new UpdateInstrumentTestConfiguration(version,
            new[] { new InstrumentTestConfigurationItem(firstId, "Glucose", "GLU", 1, "BIO-001", null, true) });

        var result = Assert.IsType<OkObjectResult>(await controller.Put(instrumentId, request, default));
        var configuration = Assert.IsType<InstrumentTestConfiguration>(result.Value);
        Assert.NotEqual(version, configuration.Version);
        Assert.Equal("BIO-001", Assert.Single(configuration.Tests, test => test.TestId == firstId).LisTestId);
        Assert.False(Assert.Single(configuration.Tests, test => test.TestId == secondId).IsEnabled);
        Assert.IsType<ConflictResult>(await controller.Put(instrumentId, request, default));
    }

    [Fact]
    public async Task Put_UnknownTestOrEmptyActiveCode_DoesNotChangeVersion()
    {
        await using var db = CreateContext();
        var instrumentId = Guid.NewGuid();
        var version = Guid.NewGuid();
        db.ConsumerInstruments.Add(new ConsumerInstrument { Id = instrumentId, InstrumentId = 1, TestConfigurationVersion = version });
        await db.SaveChangesAsync();
        var controller = new InstrumentTestsController(db);
        var invalid = new InstrumentTestConfigurationItem(Guid.NewGuid(), "Glucose", null, null, null, null, true);

        Assert.IsType<BadRequestResult>(await controller.Put(instrumentId, new(version, new[] { invalid }), default));
        Assert.IsType<BadRequestObjectResult>(await controller.Put(instrumentId, new(version, new[] { invalid with { InstrumentTestCode = "GLU" } }), default));
        Assert.Equal(version, (await db.ConsumerInstruments.SingleAsync()).TestConfigurationVersion);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        return new AppDbContext(options, Mock.Of<ICurrentUserService>(), NullLogger<AppDbContext>.Instance);
    }
}
