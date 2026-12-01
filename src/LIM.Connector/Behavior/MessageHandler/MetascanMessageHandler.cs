using System.Globalization;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class MetascanMessageHandler : AstmMessageHandlerBase
{
    private readonly CancellationTokenSource _stop = new();
    private Task? _exportLoop;
    private int _exportPending;
    public MetascanMessageHandler(IAstmHost host, ILogger<MetascanMessageHandler> logger, InstrumentOptions instrument, IInstrumentDataService data, int maxMessageLength = 1024 * 1024)
        : base(host, logger, instrument, data, maxMessageLength) { }

    internal void StartExporting()
    {
        if (_exportLoop != null) throw new InvalidOperationException("Export loop is already running.");
        _exportLoop = ExportLoopAsync();
    }
    private async Task ExportLoopAsync()
    {
        using var timer = new PeriodicTimer(Instrument.ExportInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                if (Interlocked.Exchange(ref _exportPending, 1) != 0) continue;
                if (!EnqueueAsync(async () => { try { await ExportResultsCoreAsync(_stop.Token).ConfigureAwait(false); } finally { Interlocked.Exchange(ref _exportPending, 0); } })) break;
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    public Task ExportResultsAsync(CancellationToken cancellationToken = default)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!EnqueueAsync(async () =>
        {
            try { await ExportResultsCoreAsync(cancellationToken).ConfigureAwait(false); done.TrySetResult(true); }
            catch (Exception ex) { done.TrySetException(ex); throw; }
        })) throw new ObjectDisposedException(nameof(MetascanMessageHandler));
        return done.Task.WaitAsync(cancellationToken);
    }

    private async Task ExportResultsCoreAsync(CancellationToken cancellationToken)
    {
        if (!Host.Channel.IsConnected || Host.Status != ChannelStatus.Idle) return;
        var results = Data.GetResultsForExport(ConsumerInstrumentId);
        if (results.Count == 0) { await TrySendToAnalyzerAsync(Array.Empty<string>(), cancellationToken).ConfigureAwait(false); return; }
        var records = new List<string>();
        var patientNumber = 1;
        foreach (var group in results.GroupBy(r => new { r.PatientExternalId, r.OrderNumber, r.Barcode }))
        {
            records.Add($"H|\\^&|||NgLAB^Beckman^Coulter|||||||P|1|{DateTime.Now:yyyyMMddHHmmss}");
            records.Add($"P|{patientNumber++}|{group.Key.PatientExternalId}||||||");
            records.Add($"O|1|{group.Key.Barcode}|{group.Key.OrderNumber}" + new string('|', 22) + "F");
            var number = 1;
            foreach (var result in group)
                records.Add($"R|{number++}|^^^{result.GetCode()}|{result.Result}|{result.Unit}||||F||||{result.GetDate()}");
            records.Add("L|1|N");
        }
        // A failed packet leaves all records eligible for retry. The integration must tolerate duplicates.
        if (!await TrySendToAnalyzerAsync(records, cancellationToken).ConfigureAwait(false)) throw new IOException("ASTM export was not completed.");
        Data.MarkExported(ConsumerInstrumentId, results.Select(r => r.Id).ToArray());
    }

    protected override void ProcessOrderMessage(AstmMessage message)
    {
        Patient? patient = null;
        foreach (var record in message.Records)
        {
            var fields = record.Split(message.FieldDelimiter);
            if (AstmMessage.GetRecordType(record) == 'P')
            {
                if (fields.Length < 9 || fields[2].Length == 0) throw new FormatException("Incomplete Metascan patient.");
                var name = fields[5].Split(message.ComponentDelimiter);
                patient = new Patient
                {
                    ExternalId = fields[2],
                    LastName = name[0],
                    FirstName = name.Length > 1 ? name[^1] : null,
                    BirthDate = DateTime.TryParseExact(fields[7], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var birth) ? birth : null,
                    Gender = fields[8] == "M" ? PatientGender.Male : fields[8] == "F" ? PatientGender.Female : PatientGender.Unknown
                };
            }
            if (AstmMessage.GetRecordType(record) != 'O') continue;
            if (patient == null || fields.Length < 26 || fields[2].Length == 0 || fields[4].Length == 0)
                throw new FormatException("Incomplete Metascan order.");
            var date = fields[7].Length == 0 ? DateTime.Today : DateTime.ParseExact(fields[7][..Math.Min(8, fields[7].Length)], "yyyyMMdd", CultureInfo.InvariantCulture);
            var order = new Order
            {
                ConsumerInstrumentId = ConsumerInstrumentId,
                Patient = patient,
                Barcode = fields[2].Trim(),
                Date = date,
                Number = fields[3].Length == 0 ? $"{patient.ExternalId}_{date:yyyyMMdd}" : fields[3].Trim(),
                Biomaterial = ParseBiomaterial(fields[15]),
                Type = fields[25],
                Analyses = fields[4].Split(message.RepeatDelimiter).Select(value => ParseAnalysis(value, message.ComponentDelimiter)).Distinct().ToList()
            };
            if (!Data.LinkOrder(order)) throw new IOException("LIS rejected the Metascan order.");
        }
        // Result packets are already recorded by the base result handler.
        if (!message.IsResult) foreach (var raw in message.RawData) SaveRaw(raw, message.RemoteAddress);
    }

    private static Biomaterial ParseBiomaterial(string value) => value.Trim().ToUpperInvariant() switch
    {
        "SERUM" => Biomaterial.Serum,
        "URINE" => Biomaterial.Urine,
        "BLOOD" => Biomaterial.WholeBlood,
        "PLASMA" => Biomaterial.Plasma,
        _ => Biomaterial.Unknown
    };

    private static Analysis ParseAnalysis(string value, char componentDelimiter)
    {
        var components = value.Split(componentDelimiter);
        var code = (components.Length > 3 ? components[3] : components[0]).Trim();
        if (code.Length == 0) throw new FormatException("Metascan order contains an empty analysis code.");
        return new Analysis("", code);
    }

    public override async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_exportLoop != null) await _exportLoop.ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }
}
