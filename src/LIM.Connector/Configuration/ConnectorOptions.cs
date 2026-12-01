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
public enum InstrumentProfile { DefaultAstm, Saphir400, Miura, AU480, Metascan, DefaultHl7, MedicalSystem, ThermoFisherScentific }

public sealed class TransportOptions
{
    public TransportMode Mode { get; set; } = TransportMode.Server;
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 9125;
    public Encoding Encoding { get; set; } = Encoding.Latin1;
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxReconnectDelay { get; set; } = TimeSpan.FromSeconds(30);
    public int MaxMessageLength { get; set; } = 1024 * 1024;

    internal TransportOptions WithEncoding(Encoding encoding) => new()
    {
        Mode = Mode,
        Host = Host,
        Port = Port,
        Encoding = encoding,
        ReconnectDelay = ReconnectDelay,
        MaxReconnectDelay = MaxReconnectDelay,
        MaxMessageLength = MaxMessageLength
    };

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
    public bool ValidateChecksum { get; set; } = true;
    // Maximum payload in wire bytes; seven additional bytes make the LIS01 frame.
    public int MaxFrameSize { get; set; } = 63993;
    public int MaxFrameAttempts { get; set; } = 6;
    public TimeSpan EstablishmentTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public TimeSpan AckTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(15);
    public TimeSpan ReceiveTimeout { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan NakRetryDelay { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan ContentionTimeout { get; set; } = TimeSpan.FromSeconds(20);
    public TimeSpan ReceiverInterruptDelay { get; set; } = TimeSpan.FromSeconds(15);
    public AstmCompatibilityOptions Compatibility { get; set; } = new();

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Compatibility);
        if (!Enum.IsDefined(typeof(AstmRecordTermination), Compatibility.RecordTermination)
            || !Enum.IsDefined(typeof(AstmKeepAliveMode), Compatibility.KeepAliveMode))
            throw new ArgumentException("Unknown ASTM record termination or KeepAlive mode.");
        if (Compatibility.RecordTermination == AstmRecordTermination.FrameEnd
            && (!Compatibility.SingleFrameRecords || Compatibility.AllowMultipleRecordsPerMessage))
            throw new ArgumentException("Frame-end records require a single record in a single frame.");
        if (Compatibility.ReceiveWithoutEnquiry && Compatibility.InitializeWithEnquiryAndEot)
            throw new ArgumentException("ASTM connection initialization modes are mutually exclusive.");
        if (MaxFrameSize is < 1 or > 63993 || MaxFrameAttempts is < 1 or > 6)
            throw new ArgumentException("ASTM payload must be 1..63993 bytes and attempts 1..6.");
        if (new[] { EstablishmentTimeout, AckTimeout, WriteTimeout, ReceiveTimeout, NakRetryDelay, ContentionTimeout, ReceiverInterruptDelay }
            .Any(timeout => timeout <= TimeSpan.Zero || timeout.TotalMilliseconds > uint.MaxValue - 1))
            throw new ArgumentException("ASTM timeouts must be positive finite timer durations.");
        if (Compatibility.InitializationDelay < TimeSpan.Zero || Compatibility.InitializationDelay.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(Compatibility.InitializationDelay));
    }

    internal AstmOptions Snapshot()
    {
        Validate();
        return new()
        {
            ValidateChecksum = ValidateChecksum,
            MaxFrameSize = MaxFrameSize,
            MaxFrameAttempts = MaxFrameAttempts,
            EstablishmentTimeout = EstablishmentTimeout,
            AckTimeout = AckTimeout,
            WriteTimeout = WriteTimeout,
            ReceiveTimeout = ReceiveTimeout,
            NakRetryDelay = NakRetryDelay,
            ContentionTimeout = ContentionTimeout,
            ReceiverInterruptDelay = ReceiverInterruptDelay,
            Compatibility = new AstmCompatibilityOptions
            {
                ReceiveWithoutEnquiry = Compatibility.ReceiveWithoutEnquiry,
                InitializeWithEnquiryAndEot = Compatibility.InitializeWithEnquiryAndEot,
                InitializationDelay = Compatibility.InitializationDelay,
                SendIdleAcknowledgment = Compatibility.SendIdleAcknowledgment,
                AllowMultipleRecordsPerMessage = Compatibility.AllowMultipleRecordsPerMessage,
                RecordTermination = Compatibility.RecordTermination,
                SingleFrameRecords = Compatibility.SingleFrameRecords,
                KeepAliveMode = Compatibility.KeepAliveMode
            }
        };
    }
}

/// <summary>Explicit vendor deviations. All are disabled in the standard LIS01/LIS02 profile.</summary>
public sealed class AstmCompatibilityOptions
{
    public bool ReceiveWithoutEnquiry { get; set; }
    public bool InitializeWithEnquiryAndEot { get; set; }
    public TimeSpan InitializationDelay { get; set; } = TimeSpan.FromMilliseconds(250);
    public bool SendIdleAcknowledgment { get; set; }
    public bool AllowMultipleRecordsPerMessage { get; set; }
    public AstmRecordTermination RecordTermination { get; set; } = AstmRecordTermination.CarriageReturn;
    public bool SingleFrameRecords { get; set; }
    public AstmKeepAliveMode KeepAliveMode { get; set; } = AstmKeepAliveMode.Disabled;
}

public enum AstmRecordTermination { CarriageReturn, FrameEnd }
public enum AstmKeepAliveMode { Disabled, Ignore, Echo }

public sealed class InstrumentOptions
{
    public Guid ConsumerInstrumentId { get; set; }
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
    public ThermoFisherScentificOptions ThermoFisherScentific { get; set; } = new();
    public MiuraOptions Miura { get; set; } = new();

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Transport);
        ArgumentNullException.ThrowIfNull(Astm);
        ArgumentNullException.ThrowIfNull(Instrument);
        Transport.Validate();
        if (Instrument.ConsumerInstrumentId == Guid.Empty)
            throw new ArgumentException("ConsumerInstrumentId must identify an installed instrument.", nameof(Instrument.ConsumerInstrumentId));
        if (!Enum.IsDefined(typeof(InstrumentProfile), Instrument.Profile)) throw new ArgumentOutOfRangeException(nameof(Instrument.Profile));
        Astm.Validate();
        if (Instrument.Profile == InstrumentProfile.Miura)
        {
            ArgumentNullException.ThrowIfNull(Miura);
            Miura.Validate();
        }
        if (Instrument.Profile == InstrumentProfile.ThermoFisherScentific)
        {
            ArgumentNullException.ThrowIfNull(ThermoFisherScentific);
            ThermoFisherScentific.Validate();
            if (Astm.Compatibility.ReceiveWithoutEnquiry || Astm.Compatibility.InitializeWithEnquiryAndEot
                || Astm.Compatibility.SendIdleAcknowledgment || Astm.Compatibility.AllowMultipleRecordsPerMessage
                || Astm.Compatibility.RecordTermination != AstmRecordTermination.CarriageReturn
                || Astm.Compatibility.KeepAliveMode != AstmKeepAliveMode.Disabled)
                throw new ArgumentException("ThermoFisherScentific uses the standard ASTM session without vendor handshake deviations.");
        }
        if (Instrument.ExportInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(Instrument.ExportInterval));
    }
}
