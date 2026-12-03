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

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("lis_adapter");
        model.Entity<StoredOrder>().ToTable("orders").HasKey(x => x.Id);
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

public sealed class StoredOrder
{
    public Guid Id { get; set; }
    public string SourceId { get; set; } = "";
    public int Version { get; set; }
    public bool IsCancelled { get; set; }
    public string Payload { get; set; } = "";
}

public sealed class OrderRevision
{
    public Guid OrderId { get; set; }
    public int Version { get; set; }
    public string Fingerprint { get; set; } = "";
    public Guid EventId { get; set; }
}

public sealed class OutboxMessage
{
    public long Sequence { get; set; }
    public Guid Id { get; set; }
    public string Payload { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

public sealed class InboxMessage
{
    public string Key { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public DateTimeOffset StoredAt { get; set; }
}

/// <summary>Оригинальные байты и заголовки Rebus сохраняются до десериализации.</summary>
public sealed class IncomingTransportMessage
{
    public string Key { get; set; } = "";
    public string Headers { get; set; } = "";
    public byte[] Body { get; set; } = Array.Empty<byte>();
    public DateTimeOffset StoredAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? LastError { get; set; }
}

public sealed class ReceivedTestResultEntity
{
    public string TransportKey { get; set; } = "";
    public long Cursor { get; set; }
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Payload { get; set; } = "";
    public DateTimeOffset StoredAt { get; set; }
    public DateTimeOffset? AcceptedByLisAt { get; set; }
    public string ProcessingState { get; set; } = "Pending";
}

public sealed class ReceivedQualityControlEntity
{
    public string TransportKey { get; set; } = "";
    public long Cursor { get; set; }
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Payload { get; set; } = "";
    public DateTimeOffset StoredAt { get; set; }
    public string ProcessingState { get; set; } = "Pending";
}

public sealed class RawInstrumentDataEntity
{
    public string TransportKey { get; set; } = "";
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public Guid SessionId { get; set; }
    public long SequenceNumber { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
    public int Direction { get; set; }
    public byte[] Payload { get; set; } = Array.Empty<byte>();
}
