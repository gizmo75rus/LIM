using System.Text;
using LIM.Connector.Models;

namespace LIM.Connector.Configuration;

/// <summary>Gallery / Indiko N12027 8.3A. Override sample types to match a Gallery configuration.</summary>
public sealed class ThermoFisherScentificOptions
{
    public char OrderAction { get; set; } = 'A';
    public Dictionary<Biomaterial, int> SampleTypes { get; set; } = new()
    {
        [Biomaterial.Serum] = 1,
        [Biomaterial.Plasma] = 2,
        [Biomaterial.Urine] = 3,
        [Biomaterial.CerebrospinalFluid] = 4,
        [Biomaterial.OralFluid] = 5,
        [Biomaterial.WholeBlood] = 6,
        [Biomaterial.HemolyzedBlood] = 7,
        [Biomaterial.Other] = 8
    };

    internal static Encoding WireEncoding => CodePagesEncodingProvider.Instance.GetEncoding(1252,
        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(SampleTypes);
        if (OrderAction is not ('A' or 'N')) throw new ArgumentException("Order action must be A (add) or N (new).");
        if (SampleTypes.Any(pair => !Enum.IsDefined(typeof(Biomaterial), pair.Key) || pair.Value is < 1 or > 8))
            throw new ArgumentException("Sample types must map a known biomaterial to a value from 1 to 8.");
    }

    internal ThermoFisherScentificOptions Snapshot()
    {
        Validate();
        return new() { OrderAction = OrderAction, SampleTypes = new(SampleTypes) };
    }
}
