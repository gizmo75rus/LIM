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

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("lis_adapter");
        model.Entity<ReceivedInstrumentEvent>().ToTable("instrument_events").HasKey(e => new { e.Kind, e.Id });
        model.Entity<StoredOrder>().ToTable("orders").HasKey(x => x.Id);
        model.Entity<StoredOrder>().HasIndex(x => new { x.SourceId, x.ConsumerInstrumentId });
        model.Entity<OrderRevision>().ToTable("order_revisions").HasKey(x => new { x.OrderId, x.Version });
        model.Entity<OutboxMessage>().ToTable("outbox").HasKey(x => x.Id);
        model.Entity<OutboxMessage>().Property(x => x.Sequence).ValueGeneratedOnAdd();
        model.Entity<OutboxMessage>().HasIndex(x => x.Sequence).IsUnique();
        model.Entity<OutboxMessage>().HasIndex(x => new { x.SentAt, x.CreatedAt });
        model.Entity<InboxMessage>().ToTable("inbox").HasKey(x => x.Key);
        model.Entity<IncomingTransportMessage>().ToTable("incoming_messages").HasKey(x => x.Key);
        model.Entity<ReceivedTestResultEntity>().ToTable("test_results").HasKey(x => x.Cursor);
        model.Entity<ReceivedTestResultEntity>().HasIndex(x => x.Id).IsUnique();
        model.Entity<ReceivedQualityControlEntity>().ToTable("quality_control_results").HasKey(x => x.Cursor);
        model.Entity<ReceivedQualityControlEntity>().HasIndex(x => x.Id).IsUnique();
        model.Entity<RawInstrumentDataEntity>().ToTable("raw_data").HasKey(x => x.Id);
        model.Entity<RawInstrumentDataEntity>().HasIndex(x => new { x.SessionId, x.SequenceNumber });
    }
}
