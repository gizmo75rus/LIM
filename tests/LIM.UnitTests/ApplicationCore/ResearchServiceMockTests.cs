using LIM.ApplicationCore.Dto;
using LIM.ApplicationCore.Exceptions;
using LIM.ApplicationCore.Models;
using LIM.ApplicationCore.Services;
using LIM.SharedKernel.BaseModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using LIM.Infrastructure.Data;
using LIM.SharedKernel.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.ApplicationCore;

/// <summary>
/// Тестирование ResearchService с SQLite в temp-файлах.
/// Каждый тест создаёт изолированную БД (уникальный файл).
/// Seed-данные сохраняются через отдельный контекст на тот же файл — сервисный контекст видит данные.
/// </summary>
[Trait("Category", "Unit")]
public sealed class ResearchServiceMockTests : IDisposable
{
    private readonly List<string> _dbPaths = new();

    /// <summary>
    /// Создаёт уникальный путь к SQLite-файлу для текущего теста.
    /// Все контексты в рамках одного теста используют ОДИН и тот же файл.
    /// </summary>
    private string CreateDbPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ResearchTest_{Guid.NewGuid()}.sqlite");
        _dbPaths.Add(path);
        return path;
    }

    private ResearchTestDbContext CreateContext(string dbPath)
    {
        var ctx = new ResearchTestDbContext(dbPath);
        return ctx;
    }

    /// <summary>
    /// Создаёт Instrument, Consumer, ConsumerInstrument и TestCatalog.
    /// Использует отдельный контекст на тот же файл БД.
    /// </summary>
    private static async Task<(Guid ConsumerInstrumentId, Guid TestCatalogId)> SeedBaseEntitiesAsync(string dbPath, int instId, int consId)
    {
        using var ctx = new ResearchTestDbContext(dbPath);
        await ctx.Instruments.AddAsync(new Instrument { Id = instId, Model = $"Test-{instId}" });
        await ctx.Consumers.AddAsync(new Consumer { Id = consId, Name = $"Lab{consId}" });

        var ciId = Guid.NewGuid();
        await ctx.ConsumerInstruments.AddAsync(new ConsumerInstrument { Id = ciId, InstrumentId = instId, ConsumerId = consId });

        var tcId = Guid.NewGuid();
        await ctx.TestCatalogs.AddAsync(new TestCatalog { Id = tcId, Name = "Glucose Master", InstrumentId = instId });

        await ctx.SaveChangesAsync();

        return (ciId, tcId);
    }

    /// <summary>
    /// Создаёт ConsumerInstrument без TestCatalog.
    /// </summary>
    private static async Task<Guid> SeedConsumerInstrumentAsync(string dbPath, int instId, int consId)
    {
        using var ctx = new ResearchTestDbContext(dbPath);
        await ctx.Instruments.AddAsync(new Instrument { Id = instId, Model = $"Test-{instId}" });
        await ctx.Consumers.AddAsync(new Consumer { Id = consId, Name = $"Lab{consId}" });

        var ciId = Guid.NewGuid();
        await ctx.ConsumerInstruments.AddAsync(new ConsumerInstrument { Id = ciId, InstrumentId = instId, ConsumerId = consId });

        await ctx.SaveChangesAsync();

        return ciId;
    }

    private static ResearchService CreateService(ResearchTestDbContext ctx)
    {
        var repository = new EfRepository(ctx.DbContext, NullLogger<EfRepository>.Instance);
        return new ResearchService(NullLogger<ResearchService>.Instance, repository);
    }

    #region GetLookup — ID 100_000+

    [Fact]
    public async Task GetLookup_ReturnsLookups_ForConsumerInstrument()
    {
        var dbPath = CreateDbPath();
        var (ciId, _) = await SeedBaseEntitiesAsync(dbPath, 100_001, 100_001);

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        await ctx.Researches.AddAsync(new Research { Id = 100_001, ConsumerInstrumentId = ciId, Name = "Glucose", TestId = Guid.NewGuid() });
        await ctx.Researches.AddAsync(new Research { Id = 100_002, ConsumerInstrumentId = ciId, Name = "Lactate", TestId = Guid.NewGuid() });
        await ctx.SaveChangesAsync();

        // Act
        var result = await service.GetLookup(ciId);

        // Assert
        var list = result.ToList();
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public async Task GetLookup_ReturnsEmpty_ForNoResearch()
    {
        var dbPath = CreateDbPath();

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act
        var result = await service.GetLookup(Guid.NewGuid());

        // Assert
        Assert.Empty(result);
    }

    [Fact]
    public async Task GetLookup_HandlesNullName()
    {
        var dbPath = CreateDbPath();
        var ciId = await SeedConsumerInstrumentAsync(dbPath, 100_002, 100_002);

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        await ctx.Researches.AddAsync(new Research { Id = 100_003, ConsumerInstrumentId = ciId, Name = null!, TestId = Guid.NewGuid() });
        await ctx.SaveChangesAsync();

        // Act
        var result = await service.GetLookup(ciId);

        // Assert
        var lookup = result.First() as LIM.SharedKernel.BaseModels.Lookup;
        Assert.Equal(string.Empty, lookup.Value);
    }

    #endregion

    #region GetById — ID 200_000+

    [Fact]
    public async Task GetById_ReturnsDetail_WhenFound()
    {
        var dbPath = CreateDbPath();
        var (ciId, tcId) = await SeedBaseEntitiesAsync(dbPath, 200_001, 200_001);

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        var research = new Research
        {
            ConsumerInstrumentId = ciId,
            TestId = tcId,
            Name = "Glucose",
            LisTestId = "GLU001",
            MisTestId = "MIS001",
            Code = "GLU",
            Number = 1
        };
        await ctx.Researches.AddAsync(research);
        await ctx.SaveChangesAsync();

        // Act
        var result = await service.GetById(research.Id);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(research.Id, result.Id);
        Assert.Equal("Glucose", result.Name);
        Assert.Equal("GLU001", result.LisTestId);
        Assert.Equal("MIS001", result.MisTestId);
        Assert.Equal("GLU", result.Code);
        Assert.Equal(1, result.Number);

        var ci = await ctx.ConsumerInstruments.FindAsync(ciId);
        var catalog = await ctx.TestCatalogs.FindAsync(tcId);
        Assert.NotNull(ci);
        Assert.NotNull(catalog);
    }

    [Fact]
    public async Task GetById_ReturnsDetail_WithValidNavigationProperties()
    {
        // Тест: GetById корректно загружает Research с валидными FK-связями.
        var dbPath = CreateDbPath();

        using var ctx = CreateContext(dbPath);

        await ctx.Instruments.AddAsync(new Instrument { Id = 200_003, Model = "Test-200003" });
        await ctx.Consumers.AddAsync(new Consumer { Id = 200_003, Name = "Lab200003" });

        var ciId = Guid.NewGuid();
        await ctx.ConsumerInstruments.AddAsync(new ConsumerInstrument { Id = ciId, InstrumentId = 200_003, ConsumerId = 200_003 });

        var tcId = Guid.NewGuid();
        await ctx.TestCatalogs.AddAsync(new TestCatalog { Id = tcId, Name = "Lactate Master", InstrumentId = 200_003 });
        await ctx.SaveChangesAsync();

        var research = new Research
        {
            ConsumerInstrumentId = ciId,
            TestId = tcId,
            Name = "Lactate",
            LisTestId = "LAC001"
        };
        await ctx.Researches.AddAsync(research);
        await ctx.SaveChangesAsync();

        var savedId = research.Id;
        Assert.NotEqual(default(int), savedId);

        var service = CreateService(ctx);

        // Act
        var result = await service.GetById(savedId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(savedId, result.Id);
        Assert.Equal("Lactate", result.Name);
        Assert.Equal("LAC001", result.LisTestId);
        // Навигационные свойства загружены Include
        Assert.NotNull(result.ConsumerInstrumentName);
        Assert.NotNull(result.TestName);
    }

    [Fact]
    public async Task GetById_ThrowsNotFound_WhenNotExists()
    {
        var dbPath = CreateDbPath();

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act & Assert
        await Assert.ThrowsAsync<CommonException>(() => service.GetById(999_999));
    }

    #endregion

    #region Create — ID 300_000+

    [Fact]
    public async Task Create_ReturnsEntry_WhenValid()
    {
        var dbPath = CreateDbPath();
        var (ciId, tcId) = await SeedBaseEntitiesAsync(dbPath, 300_001, 300_001);

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act
        var result = await service.Create(ciId, tcId, "Glucose", "GLU001", "MIS001", "GLU", 1);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Glucose", result.Name);
        Assert.Equal("GLU001", result.LisTestId);
        Assert.Equal("MIS001", result.MisTestId);
        Assert.Equal("GLU", result.Code);

        var saved = await ctx.Researches.FirstOrDefaultAsync(r => r.Id == result.Id);
        Assert.NotNull(saved);
        Assert.Equal(ciId, saved.ConsumerInstrumentId);
        Assert.Equal(tcId, saved.TestId);
    }

    [Fact]
    public async Task Create_ThrowsNotFound_WhenConsumerInstrumentNotExists()
    {
        var dbPath = CreateDbPath();

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act & Assert
        await Assert.ThrowsAsync<CommonException>(() => service.Create(Guid.NewGuid(), Guid.NewGuid(), "Test"));
    }

    [Fact]
    public async Task Create_ThrowsNotFound_WhenTestCatalogNotExists()
    {
        var dbPath = CreateDbPath();
        var ciId = await SeedConsumerInstrumentAsync(dbPath, 300_002, 300_002);

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act & Assert
        await Assert.ThrowsAsync<CommonException>(() => service.Create(ciId, Guid.NewGuid(), "Test"));
    }

    [Fact]
    public async Task Create_HandlesNullOptionalFields()
    {
        var dbPath = CreateDbPath();
        var (ciId, tcId) = await SeedBaseEntitiesAsync(dbPath, 300_003, 300_003);

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act
        var result = await service.Create(ciId, tcId, "Test");

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Test", result.Name);
        Assert.Null(result.LisTestId);
        Assert.Null(result.MisTestId);
        Assert.Null(result.Code);
    }

    #endregion

    #region Update — ID 400_000+

    [Fact]
    public async Task Update_ModifiesFields_WhenFound()
    {
        var dbPath = CreateDbPath();
        var (ciId, tcId) = await SeedBaseEntitiesAsync(dbPath, 400_001, 400_001);

        // Seed Research в отдельном контексте на тот же файл
        using var seed = new ResearchTestDbContext(dbPath);
        var research = new Research
        {
            ConsumerInstrumentId = ciId,
            TestId = tcId,
            Name = "Original",
            LisTestId = "OLD001"
        };
        await seed.Researches.AddAsync(research);
        await seed.SaveChangesAsync();

        // Service operation — чистый контекст на тот же файл
        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act
        await service.Update(research.Id, "Updated", "NEW001", "MIS002", "GLU_NEW", 2);

        // Assert — проверяем в отдельном контексте на тот же файл
        using var verify = new ResearchTestDbContext(dbPath);
        var updated = await verify.Researches.FindAsync(research.Id);
        Assert.NotNull(updated);
        Assert.Equal("Updated", updated.Name);
        Assert.Equal("NEW001", updated.LisTestId);
        Assert.Equal("MIS002", updated.MisTestId);
        Assert.Equal("GLU_NEW", updated.Code);
        Assert.Equal(2, updated.Number);
    }

    [Fact]
    public async Task Update_ThrowsNotFound_WhenNotExists()
    {
        var dbPath = CreateDbPath();

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act & Assert
        await Assert.ThrowsAsync<CommonException>(() => service.Update(999_999, "Test"));
    }

    [Fact]
    public async Task Update_HandlesNullOptionalFields()
    {
        var dbPath = CreateDbPath();
        var (ciId, tcId) = await SeedBaseEntitiesAsync(dbPath, 400_002, 400_002);

        using var seed = new ResearchTestDbContext(dbPath);
        var research = new Research
        {
            ConsumerInstrumentId = ciId,
            TestId = tcId,
            Name = "Original",
            LisTestId = "OLD001",
            MisTestId = "MIS001",
            Code = "GLU",
            Number = 1
        };
        await seed.Researches.AddAsync(research);
        await seed.SaveChangesAsync();

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act
        await service.Update(research.Id, "Updated", null, null, null, null);

        // Assert
        using var verify = new ResearchTestDbContext(dbPath);
        var updated = await verify.Researches.FindAsync(research.Id);
        Assert.NotNull(updated);
        Assert.Equal("Updated", updated.Name);
        Assert.Null(updated.LisTestId);
        Assert.Null(updated.MisTestId);
        Assert.Null(updated.Code);
        Assert.Null(updated.Number);
    }

    #endregion

    #region Delete — ID 500_000+

    [Fact]
    public async Task Delete_RemovesResearch_WhenFound()
    {
        var dbPath = CreateDbPath();
        var (ciId, tcId) = await SeedBaseEntitiesAsync(dbPath, 500_001, 500_001);

        using var seed = new ResearchTestDbContext(dbPath);
        var research = new Research
        {
            ConsumerInstrumentId = ciId,
            TestId = tcId,
            Name = "To Delete"
        };
        await seed.Researches.AddAsync(research);
        await seed.SaveChangesAsync();

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act
        await service.Delete(research.Id);

        // Assert
        using var verify = new ResearchTestDbContext(dbPath);
        var deleted = await verify.Researches.FindAsync(research.Id);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task Delete_ThrowsNotFound_WhenNotExists()
    {
        var dbPath = CreateDbPath();

        using var ctx = CreateContext(dbPath);
        var service = CreateService(ctx);

        // Act & Assert
        await Assert.ThrowsAsync<CommonException>(() => service.Delete(999_999));
    }

    #endregion

    public void Dispose()
    {
        foreach (var path in _dbPaths)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Ignore cleanup errors
            }
        }
        _dbPaths.Clear();
    }
}

/// <summary>
/// Тестовый DbContext для ResearchService тестов — создаёт/открывает SQLite базу по пути.
/// </summary>
public sealed class ResearchTestDbContext : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _context;

    public ResearchTestDbContext(string dbPath)
    {
        _dbPath = dbPath;
        var connectionString = $"Data Source={_dbPath}";
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        var currentUserServiceMock = new Mock<ICurrentUserService>();
        currentUserServiceMock.Setup(x => x.UserName).Returns("test-user");
        currentUserServiceMock.Setup(x => x.UserId).Returns("12345");

        _context = new TestAppDbContext(options, currentUserServiceMock.Object, NullLogger<AppDbContext>.Instance);
        _context.Database.OpenConnection();
        // First context creates the DB schema; subsequent contexts attach to existing file.
        // We use a marker file per test to ensure EnsureCreated runs exactly once.
        var marker = $"{dbPath}.created";
        if (!File.Exists(marker))
        {
            _context.Database.EnsureCreated();
            File.WriteAllText(marker, "1");
        }

        // Disable FK enforcement — SQLite's handling is inconsistent with EnsureCreated()
        _context.Database.ExecuteSqlRaw("PRAGMA foreign_keys=OFF;");
    }

    /// <summary>
    /// Внутренний AppDbContext — нужен для EfRepository и прямых LINQ-запросов.
    /// </summary>
    public AppDbContext DbContext => _context;

    public DbSet<Instrument> Instruments => _context.Set<Instrument>();
    public DbSet<Consumer> Consumers => _context.Set<Consumer>();
    public DbSet<ConsumerInstrument> ConsumerInstruments => _context.Set<ConsumerInstrument>();
    public DbSet<TestCatalog> TestCatalogs => _context.Set<TestCatalog>();
    public DbSet<Research> Researches => _context.Set<Research>();

    public int SaveChanges() => _context.SaveChanges();
    public async Task<int> SaveChangesAsync(CancellationToken ct = default) => await _context.SaveChangesAsync(ct);

    public void Dispose()
    {
        try
        {
            _context.Database.CloseConnection();
        }
        catch
        {
            // Ignore disposal errors
        }

        (_context as IDisposable)?.Dispose();
    }
}

/// <summary>
/// Внутренний DbContext для ResearchTestDbContext.
/// </summary>
public sealed class TestAppDbContext : AppDbContext
{
    public TestAppDbContext(DbContextOptions<AppDbContext> options, ICurrentUserService currentUserService, ILogger<AppDbContext> logger)
        : base(options, currentUserService, logger)
    {
    }
}
