using LIM.ApplicationCore.Models;
using Microsoft.EntityFrameworkCore;

namespace LIM.LisAdapter.Persistence;

public sealed class AdapterDbContext(DbContextOptions<AdapterDbContext> options) : DbContext(options)
{
    public DbSet<StoredOrder> Orders => Set<StoredOrder>();
    public DbSet<OrderRevision> OrderRevisions => Set<OrderRevision>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<InboxMessage> Inbox => Set<InboxMessage>();
    public DbSet<ReceivedTestResultEntity> TestResults => Set<ReceivedTestResultEntity>();
    public DbSet<ReceivedQualityControlEntity> QualityControls => Set<ReceivedQualityControlEntity>();
    public DbSet<RawInstrumentDataEntity> RawData => Set<RawInstrumentDataEntity>();
    public DbSet<IncomingTransportMessage> IncomingMessages => Set<IncomingTransportMessage>();
    public DbSet<ReceivedInstrumentEvent> InstrumentEvents => Set<ReceivedInstrumentEvent>();
    public DbSet<Research> Researchs => Set<Research>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("lis_adapter");
        model.Entity<ReceivedInstrumentEvent>().ToTable("instrument_events").HasKey(e => new { e.Kind, e.Id });
        model.Entity<StoredOrder>().ToTable("orders").HasKey(x => x.Id);
        model.Entity<StoredOrder>().HasIndex(x => new { x.SourceId, x.ConsumerInstrumentId });
        model.Entity<StoredOrder>().HasIndex(x => new { x.ConsumerInstrumentId, x.Barcode }).IsUnique();
        model.Entity<OrderRevision>().ToTable("order_revisions").HasKey(x => new { x.OrderId, x.Version });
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
        model.Entity<ReceivedQualityControlEntity>().ToTable("quality_control_results").HasKey(x => x.Cursor);
        model.Entity<ReceivedQualityControlEntity>().HasIndex(x => x.Id).IsUnique();
        model.Entity<RawInstrumentDataEntity>().ToTable("raw_data").HasKey(x => x.Id);
        model.Entity<RawInstrumentDataEntity>().HasIndex(x => new { x.SessionId, x.SequenceNumber });

        // Research — персональный справочник анализов (маппинг IInstrumentTestMapping)
        model.Entity<Research>().ToTable("researchs").HasKey(x => x.Id);
        model.Entity<Research>().Property(x => x.Code).HasMaxLength(10);
        model.Entity<Research>().Property(x => x.LisTestId).HasMaxLength(50);
        model.Entity<Research>().Property(x => x.MisTestId).HasMaxLength(50);
        model.Entity<Research>().Property(x => x.Name).HasMaxLength(250);
        model.Entity<Research>().HasIndex(x => new { x.ConsumerInstrumentId, x.TestId }).IsUnique();
        model.Entity<Research>().HasOne(x => x.TestCatalog).WithMany().HasForeignKey(x => x.TestId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Research>().HasOne(x => x.ConsumerDevice).WithMany(x => x.Researchs).HasForeignKey(x => x.ConsumerInstrumentId).OnDelete(DeleteBehavior.SetNull);
    }
}
