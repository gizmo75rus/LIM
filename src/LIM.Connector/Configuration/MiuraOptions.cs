using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Enums;
using LIM.Connector.Models;

namespace LIM.Connector.Configuration;

/// <summary>Miura MNT-10910-01 revision F. Type codes must match the instrument's configuration.</summary>
public sealed class MiuraOptions
{
    public bool EchoKeepAlive { get; set; } = true;
    public Dictionary<BiomaterialType, char> SampleTypes { get; set; } = new()
    {
        [BiomaterialType.Serum] = 'S',
        [BiomaterialType.Urine] = 'U',
        [BiomaterialType.Unknown] = 'S'
    };
    public Dictionary<Sex, char> PatientTypes { get; set; } = new()
    {
        [Sex.Male] = 'M',
        [Sex.Female] = 'F',
        [Sex.Unknown] = 'U'
    };

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(SampleTypes);
        ArgumentNullException.ThrowIfNull(PatientTypes);
        if (SampleTypes.Any(pair => !Enum.IsDefined(typeof(BiomaterialType), pair.Key) || !IsTypeCode(pair.Value))
            || PatientTypes.Any(pair => !Enum.IsDefined(typeof(Sex), pair.Key) || !IsTypeCode(pair.Value)))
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
