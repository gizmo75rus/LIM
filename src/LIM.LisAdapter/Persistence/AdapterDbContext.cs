using LIM.LisAdapter.Api;
using LIM.LisAdapter.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Persistence;

public sealed class AdapterDbContext(DbContextOptions<AdapterDbContext> options) : DbContext(options)
{
    public DbSet<StoredOrder> Orders => Set<StoredOrder>();
    public DbSet<StoredSpecimen> Specimens => Set<StoredSpecimen>();
    public DbSet<OrderRevision> OrderRevisions => Set<OrderRevision>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<InboxMessage> Inbox => Set<InboxMessage>();
    public DbSet<ReceivedTestResultEntity> TestResults => Set<ReceivedTestResultEntity>();
    public DbSet<ReceivedQualityControlEntity> QualityControls => Set<ReceivedQualityControlEntity>();
    public DbSet<RawInstrumentDataEntity> RawData => Set<RawInstrumentDataEntity>();
    public DbSet<IncomingTransportMessage> IncomingMessages => Set<IncomingTransportMessage>();
    public DbSet<ReceivedInstrumentEvent> InstrumentEvents => Set<ReceivedInstrumentEvent>();
    public DbSet<StoredTestConfiguration> TestConfigurations => Set<StoredTestConfiguration>();
    public DbSet<TestConfigurationOperation> TestConfigurationOperations => Set<TestConfigurationOperation>();
    public DbSet<ResultMatchChange> ResultMatchChanges => Set<ResultMatchChange>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("lis_adapter");
        model.Entity<ReceivedInstrumentEvent>().ToTable("instrument_events").HasKey(e => new { e.Kind, e.Id });
        model.Entity<StoredOrder>().ToTable("orders").HasKey(x => x.Id);
        model.Entity<StoredSpecimen>().ToTable("specimens").HasKey(x => x.Id);
        model.Entity<StoredSpecimen>().HasIndex(x => new { x.SourceId, x.Barcode, x.CollectedAt }).IsUnique();
        model.Entity<StoredOrder>().HasOne<StoredSpecimen>().WithMany().HasForeignKey(x => x.SpecimenId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<StoredOrder>().HasIndex(x => new { x.SourceId, x.ConsumerInstrumentId });
        model.Entity<StoredOrder>().HasIndex(x => new { x.ConsumerInstrumentId, x.Barcode }).IsUnique()
            .HasFilter("\"IsCancelled\" = FALSE AND \"IsCompleted\" = FALSE");
        model.Entity<OrderRevision>().ToTable("order_revisions").HasKey(x => new { x.OrderId, x.Version });
        model.Entity<OrderRevision>().HasIndex(x => new { x.ConsumerInstrumentId, x.SourceId, x.Barcode });
        model.Entity<OutboxMessage>().ToTable("outbox").HasKey(x => x.Id);
        model.Entity<OutboxMessage>().Property(x => x.Sequence).ValueGeneratedOnAdd();
        model.Entity<OutboxMessage>().HasIndex(x => x.Sequence).IsUnique();
        model.Entity<OutboxMessage>().HasIndex(x => new { x.SentAt, x.CreatedAt });
        model.Entity<InboxMessage>().ToTable("inbox").HasKey(x => x.Key);
        model.Entity<IncomingTransportMessage>().ToTable("incoming_messages").HasKey(x => x.Key);
        model.Entity<ReceivedTestResultEntity>().ToTable("test_results").HasKey(x => x.Cursor);
        model.Entity<ReceivedTestResultEntity>().HasIndex(x => x.Id).IsUnique();
        model.Entity<ReceivedTestResultEntity>().HasIndex(x => x.OrderId);
        model.Entity<ReceivedTestResultEntity>().HasIndex(x => x.ResearchId);
        model.Entity<ResultMatchChange>().ToTable("result_match_changes").HasKey(x => x.Cursor);
        model.Entity<ResultMatchChange>().Property(x => x.Cursor).ValueGeneratedOnAdd();
        model.Entity<ResultMatchChange>().HasIndex(x => new { x.ConsumerInstrumentId, x.Cursor });
        model.Entity<ReceivedQualityControlEntity>().ToTable("quality_control_results").HasKey(x => x.Cursor);
        model.Entity<ReceivedQualityControlEntity>().HasIndex(x => x.Id).IsUnique();
        model.Entity<RawInstrumentDataEntity>().ToTable("raw_data").HasKey(x => x.Id);
        model.Entity<RawInstrumentDataEntity>().HasIndex(x => new { x.SessionId, x.SequenceNumber });

        model.Entity<StoredTestConfiguration>().ToTable("test_configurations").HasKey(x => x.ConsumerInstrumentId);
        model.Entity<TestConfigurationOperation>().ToTable("test_configuration_operations").HasKey(x => x.Id);
        model.Entity<TestConfigurationOperation>().Property(x => x.Sequence).ValueGeneratedOnAdd();
        model.Entity<TestConfigurationOperation>().HasIndex(x => x.Sequence).IsUnique();
    }
}

public static class AdapterDatabaseInitialization
{
    public static void EnsureDbCreated(this IServiceProvider services)
    {
        using var scope = services.CreateScope();
        _ = scope.ServiceProvider.GetRequiredService<IOptions<AdapterApiOptions>>().Value;
        _ = scope.ServiceProvider.GetRequiredService<IOptions<BrokerOptions>>().Value;
        var db = scope.ServiceProvider.GetRequiredService<AdapterDbContext>();
        db.Database.EnsureDeleted();
        db.Database.EnsureCreated();
    }
}
