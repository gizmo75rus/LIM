using System.Globalization;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Core;
using LIM.Connector.Models;
using LIM.SharedKernel.Enums;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class MetascanMessageHandler : AstmMessageHandlerBase
{
    private readonly CancellationTokenSource _stop = new();
    private Task? _exportLoop;
    private int _exportPending;
    public MetascanMessageHandler(IAstmHost host, ILogger<MetascanMessageHandler> logger, InstrumentOptions instrument,
        IInstrumentDataService data, int maxMessageLength = 1024 * 1024) : base(host, logger, instrument, data, maxMessageLength) { }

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
                if (!EnqueueAsync(async () =>
                {
                    try { await ExportResultsCoreAsync(_stop.Token).ConfigureAwait(false); }
                    finally { Interlocked.Exchange(ref _exportPending, 0); }
                })) break;
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
    }

    public Task ExportResultsAsync(CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!EnqueueAsync(async () =>
        {
            try { await ExportResultsCoreAsync(cancellationToken).ConfigureAwait(false); completion.TrySetResult(); }
            catch (Exception exception) { completion.TrySetException(exception); throw; }
        })) throw new ObjectDisposedException(nameof(MetascanMessageHandler));
        return completion.Task.WaitAsync(cancellationToken);
    }

    private async Task ExportResultsCoreAsync(CancellationToken ct)
    {
        if (!Host.Channel.IsConnected || Host.Status != ChannelStatus.Idle) return;
        var results = await Data.GetExportResultsAsync(ConsumerInstrumentId, ct).ConfigureAwait(false);
        if (results.Count == 0) return;
        var records = new List<string>();
        var patientNumber = 0;
        foreach (var group in results.GroupBy(r => new { r.ExternalPatientId, r.ExternalOrderId, r.Barcode }))
        {
            records.Add($"H|\\^&|||NgLAB^Beckman^Coulter|||||||P|1|{DateTime.Now:yyyyMMddHHmmss}");
            records.Add($"P|{++patientNumber}|{Field(group.Key.ExternalPatientId)}||||||");
            records.Add($"O|1|{Field(group.Key.Barcode)}|{Field(group.Key.ExternalOrderId)}" + new string('|', 22) + "F");
            var number = 0;
            foreach (var result in group)
            {
                if (result.Id == Guid.Empty || result.ConsumerInstrumentId != ConsumerInstrumentId || string.IsNullOrEmpty(result.InstrumentTestCode))
                    throw new InvalidOperationException("Invalid export assignment.");
                var value = result.Value.RawValue ?? result.Value.NumericValue?.ToString(CultureInfo.InvariantCulture);
                records.Add($"R|{++number}|^^^{Field(result.InstrumentTestCode)}|{Field(value)}|{Field(result.Value.Unit)}||||F||||{result.MeasuredAt?.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}");
            }
            records.Add("L|1|N");
        }
        if (!await TrySendToAnalyzerAsync(records, ct).ConfigureAwait(false)) throw new IOException("ASTM export was not completed.");
        await Data.CompleteExportAsync(ConsumerInstrumentId, results.Select(r => r.Id).ToArray(), ct).ConfigureAwait(false);
    }

    protected override async Task ProcessOrderMessageAsync(AstmMessage message)
    {
        PatientContextData? patient = null;
        string? birthDate = null;
        var number = 0;
        foreach (var record in message.Records)
        {
            var fields = record.Split(message.FieldDelimiter);
            if (AstmMessage.GetRecordType(record) == 'P')
            {
                if (fields.Length < 9) throw new FormatException("Incomplete Metascan patient.");
                birthDate = fields[7];
                // Календарный возраст не вычисляем без согласованной временной зоны и момента исследования.
                patient = new PatientContextData { Sex = fields[8] == "M" ? Sex.Male : fields[8] == "F" ? Sex.Female : Sex.Unknown };
            }
            if (AstmMessage.GetRecordType(record) != 'O') continue;
            if (patient == null || fields.Length < 26 || fields[2].Length == 0 || fields[4].Length == 0)
                throw new FormatException("Incomplete Metascan order.");
            var tests = fields[4].Split(message.RepeatDelimiter).Select(value =>
            {
                var parts = value.Split(message.ComponentDelimiter);
                var code = (parts.Length > 3 ? parts[3] : parts[0]).Trim();
                return code.Length == 0 ? throw new FormatException("Empty Metascan test code.") : code;
            }).ToArray();
            await Data.AcceptOrderAsync(new ReceivedOrder
            {
                Id = InstrumentIdentity.Create(MessageContext.Id.ToString(), "order", (++number).ToString(CultureInfo.InvariantCulture)),
                Context = MessageContext, ExternalOrderId = fields[3],
                Specimen = new SpecimenData { Barcode = fields[2].Trim(), BiomaterialType = ParseBiomaterial(fields[15]) },
                PatientContext = patient, InstrumentTestCodes = tests, RawMessage = string.Concat(message.RawData),
                AdditionalData = new() { ["patientBirthDateRaw"] = System.Text.Json.JsonSerializer.SerializeToElement(birthDate) }
            }).ConfigureAwait(false);
        }
    }

    private static BiomaterialType ParseBiomaterial(string value) => value.Trim().ToUpperInvariant() switch
    {
        "SERUM" => BiomaterialType.Serum, "URINE" => BiomaterialType.Urine,
        "BLOOD" => BiomaterialType.WholeBlood, "PLASMA" => BiomaterialType.Plasma, _ => BiomaterialType.Unknown
    };

    private static string Field(string? value)
    {
        if (value?.Any(ch => char.IsControl(ch) || ch is '|' or '^' or '&' or '\\') == true)
            throw new FormatException("Invalid ASTM export field.");
        return value ?? "";
    }

    public override async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_exportLoop != null) await _exportLoop.ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }
}
