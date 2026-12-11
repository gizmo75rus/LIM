namespace LIM.LisAdapter.Persistence;

/// <summary>Пробирка и период уникальности её штрихкода в пределах источника ЛИС.</summary>
public sealed class StoredSpecimen
{
    public Guid Id { get; set; }
    public string SourceId { get; set; } = "";
    public string Barcode { get; set; } = "";
    public DateTimeOffset CollectedAt { get; set; }
    public DateTimeOffset UniqueUntil { get; set; }
    public int BiomaterialType { get; set; }
    public int UniquenessMonths { get; set; }
    public int UniquenessAdditionalDays { get; set; }
}
