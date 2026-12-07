using LIM.ApplicationCore.Models;
using LIM.Infrastructure.Data;
using LIM.SharedKernel.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Infrastructure.Data;

/// <summary>Validates the application's real relational model without connecting to PostgreSQL.</summary>
[Trait("Category", "Unit")]
public sealed class PostgresModelTests
{
    [Fact]
    public void Model_NpgsqlProvider_GeneratesSchemaAndTranslatesCollectionFilter()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=lim_model_test;Username=test;Password=test")
            .Options;
        using var context = new AppDbContext(options, Mock.Of<ICurrentUserService>(), NullLogger<AppDbContext>.Instance);

        var schema = context.Database.GenerateCreateScript();
        var ids = new[] { 1, 2, 3 };
        var query = context.Consumers.Where(consumer => ids.Contains(consumer.Id)).ToQueryString();

        Assert.Equal("consumers", context.Model.FindEntityType(typeof(Consumer))!.GetTableName());
        Assert.Contains("CREATE TABLE consumers", schema, StringComparison.Ordinal);
        Assert.Contains("FROM consumers", query, StringComparison.Ordinal);
        Assert.Contains("WHERE", query, StringComparison.Ordinal);
    }
}
