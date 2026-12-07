using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.Host;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LIM.Connector;

/// <summary>Owns one instrument session. Create a new connector after it has been stopped.</summary>
public sealed class Connector : IAsyncDisposable
{
    private Task? _run;
    private readonly MetascanMessageHandler? _metascan;
    private int _started;
    private bool _disposed;
    public IHost Host { get; }
    public IMessageHandler Handler { get; }

    public Connector(ConnectorOptions options, IInstrumentDataService data, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        options.Validate();
        var transport = options.Instrument.Profile == InstrumentProfile.ThermoFisherScentific
            ? options.Transport.WithEncoding(ThermoFisherScentificOptions.WireEncoding) : options.Transport;
        ITransportChannel channel = transport.Mode == TransportMode.Server
            ? new TcpChannelServer(transport, loggerFactory.CreateLogger<TcpChannelServer>())
            : new TcpChannelClient(transport, loggerFactory.CreateLogger<TcpChannelClient>());
        channel = new JournaledTransportChannel(channel, data, options.Instrument.ConsumerInstrumentId, options.Instrument.Profile,
            loggerFactory.CreateLogger<JournaledTransportChannel>());
        var maxLength = options.Transport.MaxMessageLength;
        var astm = options.Instrument.Profile == InstrumentProfile.Miura ? options.Miura.ConfigureAstm(options.Astm) : options.Astm;
        Host = options.Instrument.Profile switch
        {
            InstrumentProfile.Metascan => new MetascanHost(channel, loggerFactory.CreateLogger<MetascanHost>(), options.Astm, maxLength),
            InstrumentProfile.AU480 => new BeckmanCoulterHost(channel, loggerFactory.CreateLogger<BeckmanCoulterHost>(), maxLength),
            InstrumentProfile.DefaultHl7 or InstrumentProfile.MedicalSystem => new MllpHost(channel, loggerFactory.CreateLogger<MllpHost>(), maxLength),
            _ => new AstmHost(channel, loggerFactory.CreateLogger<AstmHost>(), astm, maxLength)
        };
        var instrument = options.Instrument;
        Handler = instrument.Profile switch
        {
            InstrumentProfile.Saphir400 => new Saphir400MessageHandler((IAstmHost)Host, loggerFactory.CreateLogger<Saphir400MessageHandler>(), instrument, data, maxLength),
            InstrumentProfile.Miura => new MiuraMessageHandler((IAstmHost)Host, loggerFactory.CreateLogger<MiuraMessageHandler>(), instrument, data, maxLength, options.Miura),
            InstrumentProfile.AU480 => new AU480MessageHandler(Host, loggerFactory.CreateLogger<AU480MessageHandler>(), instrument, data),
            InstrumentProfile.Metascan => new MetascanMessageHandler((IAstmHost)Host, loggerFactory.CreateLogger<MetascanMessageHandler>(), instrument, data, maxLength),
            InstrumentProfile.DefaultHl7 => new Hl7MessageHandler(Host, loggerFactory.CreateLogger<Hl7MessageHandler>(), instrument, data),
            InstrumentProfile.MedicalSystem => new MedicalSystemMessageHandler(Host, loggerFactory.CreateLogger<MedicalSystemMessageHandler>(), instrument, data),
            InstrumentProfile.ThermoFisherScentific => new ThermoFisherScentificMessageHandler((IAstmHost)Host,
                loggerFactory.CreateLogger<ThermoFisherScentificMessageHandler>(), instrument, data, options.ThermoFisherScentific, maxLength),
            _ => new AstmMessageHandler((IAstmHost)Host, loggerFactory.CreateLogger<AstmMessageHandler>(), instrument, data, maxLength)
        };
        _metascan = Handler as MetascanMessageHandler;
    }

    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(Connector));
        if (Interlocked.Exchange(ref _started, 1) != 0) throw new InvalidOperationException("Connector has already been started.");
        _metascan?.StartExporting();
        return _run = Host.RunAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        Host.Disconnect();
        // Drain accepted protocol records before detaching the logical handler. Otherwise a final
        // acknowledged frame still in the protocol mailbox could be lost during shutdown.
        try { if (_run != null) await _run.ConfigureAwait(false); }
        catch (Exception) { /* RunAsync owns its outcome; cleanup must also complete after cancellation or failure. */ }
        finally
        {
            try { await Host.DisposeAsync().ConfigureAwait(false); }
            finally { await Handler.DisposeAsync().ConfigureAwait(false); }
        }
    }
}

public static class ConnectorServiceCollectionExtensions
{
    /// <summary>Register IInstrumentDataService and ILoggerFactory in the calling application.</summary>
    public static IServiceCollection AddLimConnector(this IServiceCollection services, ConnectorOptions options)
    {
        options.Validate();
        services.AddTransient(sp => new Connector(options, sp.GetRequiredService<IInstrumentDataService>(), sp.GetRequiredService<ILoggerFactory>()));
        return services;
    }
}
