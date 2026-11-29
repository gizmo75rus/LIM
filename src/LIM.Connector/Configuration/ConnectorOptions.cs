using System.Text;

namespace LIM.Connector.Configuration;

/// <summary>The connector's role in the TCP connection, independent of the instrument profile.</summary>
public enum TransportMode
{
    /// <summary>The connector listens for incoming instrument connections.</summary>
    Server,
    /// <summary>The connector initiates an outgoing connection to the instrument.</summary>
    Client
}
public enum InstrumentProfile { DefaultAstm, Saphir400, Miura, AU480, Metascan, DefaultHl7, MedicalSystem }

public sealed class TransportOptions
{
    public TransportMode Mode { get; set; } = TransportMode.Server;
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 9125;
    public Encoding Encoding { get; set; } = Encoding.ASCII;
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxReconnectDelay { get; set; } = TimeSpan.FromSeconds(30);
    public int MaxMessageLength { get; set; } = 1024 * 1024;

    internal void Validate()
    {
        if (!Enum.IsDefined(typeof(TransportMode), Mode)) throw new ArgumentOutOfRangeException(nameof(Mode));
        if (Port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(Port));
        if (string.IsNullOrWhiteSpace(Host)) throw new ArgumentException("Host is required.");
        ArgumentNullException.ThrowIfNull(Encoding);
        if (Encoding is UnicodeEncoding or UTF32Encoding) throw new ArgumentException("Use ASCII, UTF-8 or a single-byte encoding.");
        if (ReconnectDelay <= TimeSpan.Zero || MaxReconnectDelay < ReconnectDelay) throw new ArgumentOutOfRangeException(nameof(ReconnectDelay));
        if (MaxMessageLength < 16) throw new ArgumentOutOfRangeException(nameof(MaxMessageLength));
    }
}

public sealed class AstmOptions
{
    // Legacy drivers accepted frames without checking their checksum. Enable per instrument after validation.
    public bool ValidateChecksum { get; set; }
    public int MaxFrameSize { get; set; } = 63993;
    public int RetryCount { get; set; } = 5;
    public TimeSpan AckTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public TimeSpan ReceiveTimeout { get; set; } = TimeSpan.FromSeconds(30);
}

public sealed class InstrumentOptions
{
    public int Id { get; set; }
    public string SystemName { get; set; } = "LIS";
    public string Name { get; set; } = "ANALYZER";
    public InstrumentProfile Profile { get; set; }
    public TimeSpan ExportInterval { get; set; } = TimeSpan.FromMinutes(1);
}

public sealed class ConnectorOptions
{
    public TransportOptions Transport { get; set; } = new();
    public AstmOptions Astm { get; set; } = new();
    public InstrumentOptions Instrument { get; set; } = new();

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Transport);
        ArgumentNullException.ThrowIfNull(Astm);
        ArgumentNullException.ThrowIfNull(Instrument);
        Transport.Validate();
        if (!Enum.IsDefined(typeof(InstrumentProfile), Instrument.Profile)) throw new ArgumentOutOfRangeException(nameof(Instrument.Profile));
        if (Astm.MaxFrameSize < 1 || Astm.RetryCount < 0 || Astm.AckTimeout <= TimeSpan.Zero || Astm.ReceiveTimeout <= TimeSpan.Zero)
            throw new ArgumentException("Invalid ASTM settings.");
        if (Instrument.ExportInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(Instrument.ExportInterval));
    }
}
