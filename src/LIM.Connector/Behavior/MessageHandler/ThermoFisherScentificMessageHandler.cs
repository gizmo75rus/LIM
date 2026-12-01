using System.Globalization;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Core;
using LIM.Connector.Models;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

/// <summary>Thermo Fisher Scientific Gallery / Indiko, N12027 revision 8.3A.</summary>
public sealed class ThermoFisherScentificMessageHandler : AstmMessageHandlerBase
{
    private const int MaxRecordLength = 247;
    private readonly ThermoFisherScentificOptions _options;

    public ThermoFisherScentificMessageHandler(IAstmHost host, ILogger<ThermoFisherScentificMessageHandler> logger,
        InstrumentOptions instrument, IInstrumentDataService data, ThermoFisherScentificOptions? options = null,
        int maxMessageLength = 1024 * 1024)
        : base(Validate(host, options), logger, instrument, data, maxMessageLength)
    {
        _options = (options ?? new()).Snapshot();
    }

    private static IAstmHost Validate(IAstmHost host, ThermoFisherScentificOptions? options)
    {
        options?.Validate();
        return host;
    }

    protected override void ValidateRecord(string record)
    {
        if (record.Length > MaxRecordLength) throw new FormatException("ThermoFisherScentific record exceeds 247 characters.");
    }

    protected override void ProcessMessage(AstmMessage message)
    {
        // Also keep query replies and application errors which contain no R record.
        foreach (var raw in message.RawData) SaveRaw(raw, message.RemoteAddress);
        var rawMessage = string.Concat(message.RawData);
        var results = new List<ReceivedResult>();
        string? patient = null;
        string[]? order = null;
        ReceivedResult? current = null;
        var headerQc = false;
        var errors = new List<string>();
        foreach (var record in message.Records)
        {
            var fields = record.Split(message.FieldDelimiter);
            switch (AstmMessage.GetRecordType(record))
            {
                case 'H': headerQc = Field(fields, 12) == "Q"; break;
                case 'P': patient = Field(fields, 3); order = null; current = null; break;
                case 'O': order = fields; current = null; break;
                case 'R':
                    if (order == null) throw new FormatException("ThermoFisherScentific result without order.");
                    var sample = Field(order, 3).Split(message.ComponentDelimiter);
                    var test = Field(fields, 3).Split(message.ComponentDelimiter);
                    if (Part(sample, 0).Length == 0 || Part(test, 3).Length == 0)
                        throw new FormatException("ThermoFisherScentific result requires Sample ID and test online name.");
                    current = new ReceivedResult(patient, order, fields, sample, test,
                        headerQc || Field(order, 12).Split(message.RepeatDelimiter).Contains("Q"));
                    results.Add(current);
                    break;
                case 'C':
                    var comment = new InstrumentComment(Field(fields, 3), Field(fields, 4), Field(fields, 5));
                    current?.Comments.Add(comment);
                    foreach (var text in comment.Text.Split(message.RepeatDelimiter))
                    {
                        if (text.Length > 1 && text[0] == 'E' && IsDigit(text[1]))
                            errors.Add($"ThermoFisherScentific application error for {Field(order ?? Array.Empty<string>(), 3)}: {text}");
                    }
                    break;
                case 'L':
                    var termination = Field(fields, 3);
                    if (termination is not ("" or "N" or "F" or "I")) errors.Add($"ThermoFisherScentific termination code: {termination}.");
                    else if (termination == "I") OnInfo("ThermoFisherScentific: no information available for the last query.");
                    break;
            }
        }
        // ACK accepts the wire frame, not the business operation. Never treat an error echo as an order to create.
        if (errors.Count != 0) throw new FormatException(string.Join(" ", errors));
        foreach (var result in results)
        {
            var details = new ResultDetails
            {
                Status = Field(result.Fields, 9),
                DilutionFactor = Part(result.Test, 4),
                ManualDilution = Part(result.Sample, 1),
                Rack = Part(result.Sample, 2),
                Position = Part(result.Sample, 3),
                SampleType = Field(result.Order, 16),
                OperatorId = Field(result.Fields, 11),
                AnalyzerId = Field(result.Fields, 14),
                Comments = result.Comments.ToArray()
            };
            if (result.IsQualityControl)
            {
                var lot = Field(result.Order, 21).Split(message.ComponentDelimiter);
                Data.SaveQualityControl(ConsumerInstrumentId, new QualityControlResult(Part(result.Sample, 0), Part(result.Sample, 0),
                    Part(lot, 0), Part(lot, 1), Part(lot, 2), Field(result.Fields, 4), Field(result.Fields, 5),
                    Field(result.Fields, 7), "", rawMessage)
                {
                    TestCode = Part(result.Test, 3),
                    ObservationTime = Field(result.Fields, 13),
                    Details = details
                });
            }
            else
            {
                Data.SaveResult(ConsumerInstrumentId, new InstrumentResult(result.PatientId, Part(result.Sample, 0),
                    Part(result.Test, 3), Field(result.Fields, 4), Field(result.Fields, 5), Field(result.Fields, 6),
                    Field(result.Fields, 7), "", Field(result.Fields, 13), rawMessage)
                { Details = details });
            }
        }
    }

    protected override async Task ProcessQueryMessageAsync(AstmMessage message)
    {
        var queries = message.Records.Where(record => AstmMessage.GetRecordType(record) == 'Q').ToArray();
        if (queries.Length != 1) throw new FormatException("ThermoFisherScentific requires one Q record per request.");
        var query = queries[0].Split(message.FieldDelimiter);
        if (Field(query, 2) != "1" || Field(query, 13) != "O")
            throw new NotSupportedException("ThermoFisherScentific supports Q|1 order requests with status O.");
        if (Field(query, 6) is not ("" or "R")) throw new FormatException("ThermoFisherScentific query time limit must be R.");
        var requestedTests = Field(query, 5).Split(message.RepeatDelimiter, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => Part(value.Split(message.ComponentDelimiter), 3)).ToArray();
        if (requestedTests.Any(value => value.Length == 0)) throw new FormatException("Invalid test selector in query.");
        var allTests = requestedTests.Length == 0 || requestedTests.Contains("ALL");
        var subjects = Field(query, 3).Split(message.RepeatDelimiter, StringSplitOptions.RemoveEmptyEntries);
        if (subjects.Length == 0) throw new FormatException("Sample selector is required in query.");

        var records = new List<string> { Header() };
        var patientNumber = 0;
        var initializedSamples = new HashSet<string>(StringComparer.Ordinal);
        // Construct and validate the entire response before starting ENQ: malformed DAL data must not cause a partial order.
        foreach (var subject in subjects.Distinct())
        {
            var components = subject.Split(message.ComponentDelimiter);
            if (Part(components, 0).Length != 0) throw new NotSupportedException("Patient-ID queries are not supported by ThermoFisherScentific.");
            var barcode = Part(components, 1);
            if (barcode.Length == 0) throw new FormatException("Sample ID is required in query component 2.");
            var rack = Position(Part(components, 2));
            var position = Position(Part(components, 3));
            if (barcode != "ALL") Text(barcode, 20, "Sample ID");
            var orders = Data.GetOrders(ConsumerInstrumentId, barcode == "ALL" ? null : barcode);
            foreach (var order in orders.Where(order => barcode == "ALL" || order.Barcode == barcode))
            {
                var codes = order.Analyses.Select(analysis => analysis.Code)
                    .Where(code => allTests || requestedTests.Contains(code)).Distinct().ToArray();
                if (codes.Length == 0) continue;
                var sampleId = Text(order.Barcode, 20, "Sample ID");
                records.Add(PatientRecord(++patientNumber, order.Patient));
                var sampleType = _options.SampleTypes.TryGetValue(order.Biomaterial, out var type)
                    ? type.ToString(CultureInfo.InvariantCulture)
                    : order.Biomaterial == Biomaterial.Unknown ? "" : throw new NotSupportedException($"No sample type configured for {order.Biomaterial}.");
                var action = initializedSamples.Add(sampleId) ? _options.OrderAction : 'A';
                AddOrderRecords(records, sampleId, barcode == "ALL" ? "0" : rack, barcode == "ALL" ? "0" : position, sampleType, codes, action);
            }
        }
        records.Add(patientNumber == 0 ? "L|1|N" : "L|1|F");
        foreach (var record in records)
        {
            ValidateRecord(record);
            ThermoFisherScentificOptions.WireEncoding.GetByteCount(record);
        }
        await TrySendToAnalyzerAsync(records, expectedConnectionId: message.ConnectionId).ConfigureAwait(false);
    }

    private string Header()
    {
        var fields = Fields("H", 12);
        fields[1] = "\\^&";
        fields[4] = $"1^{Text(Instrument.SystemName, 20, "LIS name")}^1.0";
        fields[11] = "P";
        return string.Join('|', fields);
    }

    private static string PatientRecord(int number, Patient patient)
    {
        if (patient.ExternalId.Length == 0) return $"P|{number}";
        var fields = Fields("P", 9);
        fields[1] = number.ToString(CultureInfo.InvariantCulture);
        fields[2] = Text(patient.ExternalId, 20, "Patient ID");
        var name = string.Join(' ', new[] { patient.LastName, patient.FirstName }.Where(value => !string.IsNullOrEmpty(value)));
        // N12027 explicitly truncates the single patient-name field to 24 characters.
        if (name.Length != 0) Text(name, int.MaxValue, "Patient name");
        fields[5] = name[..Math.Min(24, name.Length)];
        fields[7] = patient.BirthDate?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? "";
        fields[8] = patient.Gender switch { PatientGender.Male => "M", PatientGender.Female => "F", _ => "U" };
        return string.Join('|', fields);
    }

    private void AddOrderRecords(List<string> records, string sample, string rack, string position, string sampleType, string[] codes, char action)
    {
        var sequence = 1;
        var tests = new List<string>();
        foreach (var code in codes)
        {
            var test = "^^^" + Text(code, 30, "Test online name");
            var candidate = OrderRecord(sequence, sample, rack, position, sampleType, tests.Append(test), action);
            if (candidate.Length > MaxRecordLength && tests.Count > 0)
            {
                records.Add(OrderRecord(sequence++, sample, rack, position, sampleType, tests, action));
                tests.Clear();
            }
            tests.Add(test);
            ValidateRecord(OrderRecord(sequence, sample, rack, position, sampleType, tests, action));
        }
        records.Add(OrderRecord(sequence, sample, rack, position, sampleType, tests, action));
    }

    private static string OrderRecord(int sequence, string sample, string rack, string position, string sampleType, IEnumerable<string> tests, char action)
    {
        var fields = Fields("O", 26);
        fields[1] = sequence.ToString(CultureInfo.InvariantCulture);
        fields[2] = $"{sample}^0^{rack}^{position}";
        fields[4] = string.Join('\\', tests);
        fields[5] = "R";
        fields[11] = (sequence == 1 ? action : 'A').ToString();
        fields[15] = sampleType;
        fields[25] = "O";
        return string.Join('|', fields);
    }

    // Field numbers in this vendor's tables start at 1, including the record type.
    private static string Field(string[] fields, int number) => Part(fields, number - 1);
    private static string Part(string[] values, int index) => index < values.Length ? values[index] : "";
    private static string[] Fields(string type, int count)
    {
        var fields = Enumerable.Repeat("", count).ToArray(); fields[0] = type; return fields;
    }
    private static string Text(string value, int maximum, string name)
    {
        if (value.Length == 0 || value.Length > maximum || value.Any(ch => char.IsControl(ch) || ch is '|' or '\\' or '^' or '&'))
            throw new FormatException($"Invalid {name}: maximum {maximum} characters, without ASTM delimiters or control characters.");
        ThermoFisherScentificOptions.WireEncoding.GetByteCount(value);
        return value;
    }
    private static string Position(string value)
    {
        if (value.Length == 0) return "0";
        if (!value.All(IsDigit)) throw new FormatException("Rack and position must contain decimal digits.");
        return value;
    }
    private static bool IsDigit(char value) => value is >= '0' and <= '9';

    private sealed record ReceivedResult(string? PatientId, string[] Order, string[] Fields, string[] Sample, string[] Test, bool IsQualityControl)
    {
        public List<InstrumentComment> Comments { get; } = new();
    }
}
