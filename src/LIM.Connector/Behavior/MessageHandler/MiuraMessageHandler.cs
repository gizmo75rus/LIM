using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Enums;
using System.Globalization;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Core;
using LIM.Connector.Models;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

/// <summary>Miura MNT-10910-01 revision F, using the shared ASTM host.</summary>
public sealed class MiuraMessageHandler : AstmMessageHandlerBase
{
    private readonly MiuraOptions _options;
    public MiuraMessageHandler(IAstmHost host, ILogger<MiuraMessageHandler> logger, InstrumentOptions instrument,
        IInstrumentDataService data, int maxMessageLength = 1024 * 1024, MiuraOptions? options = null)
        : base(Validate(host, options), logger, instrument, data, maxMessageLength)
    {
        _options = (options ?? new()).Snapshot();
    }

    private static IAstmHost Validate(IAstmHost host, MiuraOptions? options) { options?.Validate(); return host; }
    protected override void ValidateRecord(string record)
    {
        if (record.Length > 2041) throw new FormatException("Miura Rev F requires one record per frame, at most 2041 payload bytes.");
    }

    protected override async Task ProcessQueryMessageAsync(AstmMessage message)
    {
        var queries = message.Records.Where(record => AstmMessage.GetRecordType(record) == 'Q').ToArray();
        if (queries.Length != 1) throw new FormatException("Miura requires one Q record per request.");
        var query = queries[0].Split(message.FieldDelimiter);
        if (Field(query, 2) != "1" || Field(query, 13) != "O")
            throw new NotSupportedException("Miura instrument queries must have sequence 1 and status O (test orders).");
        var sample = Text(Field(query, 3), 200, "Sample barcode");
        var selector = Field(query, 5);
        var allTests = selector == "ALL";
        var code = allTests ? "" : TestCode(selector, message.ComponentDelimiter);
        var allSamples = sample == "ALL";
        var orders = await GetOrdersAsync(allSamples ? null : sample).ConfigureAwait(false);
        var records = new List<string> { Header() };
        var patientNumber = 0;
        foreach (var order in orders.Where(order => allSamples || order.Order.Specimen.Barcode == sample))
        {
            var analyses = order.Tests.Where(analysis => allTests || analysis.Code == code).DistinctBy(analysis => analysis.Code).ToArray();
            if (analyses.Length == 0) continue;
            var barcode = Text(order.Order.Specimen.Barcode, 200, "Sample barcode");
            if (!_options.SampleTypes.TryGetValue(order.Order.Specimen.BiomaterialType, out var specimen))
                throw new NotSupportedException($"Miura sample type is not configured for {order.Order.Specimen.BiomaterialType}.");
            if (!_options.PatientTypes.TryGetValue(order.Order.PatientContext.Sex, out var patient))
                throw new NotSupportedException($"Miura patient type is not configured for {order.Order.PatientContext.Sex}.");
            records.Add($"P|{++patientNumber}|"); // Revision F ignores private patient data.
            var sequence = 0;
            foreach (var analysis in analyses)
            {
                var fields = Fields("O", 31);
                fields[1] = (++sequence).ToString(CultureInfo.InvariantCulture);
                fields[2] = barcode;
                fields[4] = "^^^" + Text(analysis.Code, 2, "Method barcode", exact: true);
                fields[5] = "R";
                fields[6] = ""; // The common assignment does not invent a collection or order timestamp.
                fields[11] = allSamples ? "N" : "A";
                fields[15] = specimen.ToString();
                fields[18] = patient.ToString();
                fields[25] = "O";
                records.Add(string.Join('|', fields));
            }
        }
        records.Add(patientNumber == 0 ? "L|1|I" : "L|1|N");
        foreach (var record in records) ValidateRecord(record);
        await TrySendToAnalyzerAsync(records, expectedConnectionId: message.ConnectionId).ConfigureAwait(false);
    }

    protected override async Task ProcessMessageAsync(AstmMessage message)
    {

        var termination = Field(message.Records[^1].Split(message.FieldDelimiter), 3);
        if (termination == "I")
        {
            if (message.IsResult || message.IsQuery) throw new FormatException("Miura sent results or a request with a no-information terminator.");
            OnInfo("Miura: no information available for the last query.");
            return;
        }
        if (termination is not ("N" or "F")) throw new FormatException($"Miura terminated the message with code {termination}.");
        if (!message.IsResult) return;

        var parsed = new List<ReceivedResult>();
        string? patient = null;
        string[]? order = null;
        ReceivedResult? current = null;
        foreach (var record in message.Records)
        {
            var fields = record.Split(message.FieldDelimiter);
            switch (AstmMessage.GetRecordType(record))
            {
                case 'P':
                    patient = Field(fields, 4).Length != 0 ? Field(fields, 4) : Field(fields, 3);
                    order = null; current = null;
                    break;
                case 'O': order = fields; current = null; break;
                case 'R':
                    if (order == null) throw new FormatException("Miura result requires an order.");
                    var barcode = Text(Field(order, 3), 200, "Sample barcode");
                    var test = TestCode(Field(fields, 3), message.ComponentDelimiter);
                    var value = Text(Field(fields, 4), 20, "Result value");
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric) || !double.IsFinite(numeric))
                        throw new FormatException("Miura result value must be a finite number in invariant format.");
                    if (Field(fields, 9) != "F") throw new NotSupportedException("Miura Rev F result status must be F.");
                    current = new ReceivedResult(patient, barcode, test, order, fields);
                    parsed.Add(current);
                    break;
                case 'C':
                    if (current == null) throw new FormatException("Miura comment requires a preceding result.");
                    var comment = Text(Field(fields, 4), 4, "Instrument comment");
                    current.Comments.Add(new InstrumentCommentData(Field(fields, 3), comment, Field(fields, 5)));
                    break;
            }
        }
        // Parse the complete logical message before calling DAL. Persistence/replay stays an application contract.
        var rawMessage = string.Concat(message.RawData);
        foreach (var result in parsed)
        {
            var details = new InstrumentResultDetails
            {
                Status = Field(result.Fields, 9),
                SampleType = Field(result.Order, 16),
                PatientType = Field(result.Order, 19),
                OperatorId = Field(result.Fields, 11),
                AnalyzerId = Field(result.Fields, 14),
                Comments = result.Comments.ToArray()
            };
            if (Field(result.Order, 12) == "Q")
            {
                await SaveQualityControlAsync(new ReceivedQualityControlResult(result.Barcode, result.Barcode, "", "", "",
                    Field(result.Fields, 4), Field(result.Fields, 5), Field(result.Fields, 7), "", rawMessage)
                { InstrumentTestCode = result.Code, ObservationTime = Field(result.Fields, 13), Details = details });
            }
            else
            {
                await SaveResultAsync(new ReceivedTestResult(result.PatientId, result.Barcode, result.Code,
                    Field(result.Fields, 4), Field(result.Fields, 5), Field(result.Fields, 6), Field(result.Fields, 7),
                    "", Field(result.Fields, 13), rawMessage)
                { Details = details });
            }
        }
    }

    private string Header()
    {
        var fields = Fields("H", 14);
        fields[1] = "\\^&"; fields[4] = Text(Instrument.SystemName, 20, "LIS name");
        fields[11] = "P"; fields[12] = "LIS2-A2"; fields[13] = DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        return string.Join('|', fields);
    }

    private static string TestCode(string value, char delimiter)
    {
        var parts = value.Split(delimiter);
        if (parts.Length != 4 || parts.Take(3).Any(part => part.Length != 0))
            throw new FormatException("Miura Rev F test identifier must be ^^^code (fourth component).");
        return Text(parts[3], 2, "Method barcode", exact: true);
    }
    private static string Text(string value, int length, string name, bool exact = false)
    {
        if (value.Length == 0 || value.Length > length || (exact && value.Length != length)
            || value.Any(ch => ch < ' ' || ch >= '\u007F' || ch is '|' or '\\' or '^' or '&'))
            throw new FormatException($"Invalid Miura {name}: expected {(exact ? "exactly" : "up to")} {length} ASCII characters without delimiters.");
        return value;
    }
    private static string Field(string[] fields, int number) => fields.Length >= number ? fields[number - 1] : "";
    private static string[] Fields(string type, int count)
    {
        var fields = Enumerable.Repeat("", count).ToArray(); fields[0] = type; return fields;
    }
    private sealed record ReceivedResult(string? PatientId, string Barcode, string Code, string[] Order, string[] Fields)
    {
        public List<InstrumentCommentData> Comments { get; } = new();
    }
}
