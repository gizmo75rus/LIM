using LIM.Connector.Models;

namespace LIM.Connector.Configuration;

/// <summary>Miura MNT-10910-01 revision F. Type codes must match the instrument's configuration.</summary>
public sealed class MiuraOptions
{
    public bool EchoKeepAlive { get; set; } = true;
    public Dictionary<Biomaterial, char> SampleTypes { get; set; } = new()
    {
        [Biomaterial.Serum] = 'S',
        [Biomaterial.Urine] = 'U',
        [Biomaterial.Unknown] = 'S'
    };
    public Dictionary<PatientGender, char> PatientTypes { get; set; } = new()
    {
        [PatientGender.Male] = 'M',
        [PatientGender.Female] = 'F',
        [PatientGender.Unknown] = 'U'
    };

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(SampleTypes);
        ArgumentNullException.ThrowIfNull(PatientTypes);
        if (SampleTypes.Any(pair => !Enum.IsDefined(typeof(Biomaterial), pair.Key) || !IsTypeCode(pair.Value))
            || PatientTypes.Any(pair => !Enum.IsDefined(typeof(PatientGender), pair.Key) || !IsTypeCode(pair.Value)))
            throw new ArgumentException("Miura type mappings require known model values and one printable ASCII character without delimiters.");
    }

    private static bool IsTypeCode(char value) => value is > ' ' and < '\u007F' && value is not ('|' or '\\' or '^' or '&');
    internal MiuraOptions Snapshot()
    {
        Validate();
        return new() { EchoKeepAlive = EchoKeepAlive, SampleTypes = new(SampleTypes), PatientTypes = new(PatientTypes) };
    }

    internal AstmOptions ConfigureAstm(AstmOptions source)
    {
        Validate();
        var options = source.Snapshot();
        options.ValidateChecksum = true;
        options.MaxFrameSize = Math.Min(options.MaxFrameSize, 2041);
        options.Compatibility = new()
        {
            RecordTermination = AstmRecordTermination.FrameEnd,
            SingleFrameRecords = true,
            KeepAliveMode = EchoKeepAlive ? AstmKeepAliveMode.Echo : AstmKeepAliveMode.Ignore
        };
        return options;
    }
}
