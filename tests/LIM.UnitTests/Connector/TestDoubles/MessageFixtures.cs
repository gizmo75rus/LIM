using System.Text;
using System.Text.RegularExpressions;

namespace LIM.UnitTests.Connector.TestDoubles;

internal static class MessageFixtures
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name))
        .Replace("\r\n", "\n").Replace('\n', '\r').TrimEnd('\r') + "\r";

    // Each line represents one directional write. Newlines in the fixture itself are formatting;
    // only explicit <CR>/<LF> tokens become wire bytes. Never append a record terminator here.
    public static IReadOnlyList<WireTransmission> ReadWireExchange(string name)
    {
        var transmissions = new List<WireTransmission>();
        foreach (var line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)).Where(line => line.Length != 0))
        {
            if (line.Length < 4 || line[0] is not ('H' or 'M') || line[1..3] != ": ")
                throw new FormatException($"Invalid wire fixture direction: {line}");
            var text = Regex.Replace(line[3..], "<([A-Z]+)>", match => match.Groups[1].Value switch
            {
                "STX" => "\u0002",
                "ETX" => "\u0003",
                "EOT" => "\u0004",
                "ENQ" => "\u0005",
                "ACK" => "\u0006",
                "NAK" => "\u0015",
                "CR" => "\u000D",
                "LF" => "\u000A",
                _ => throw new FormatException($"Unknown control token: {match.Value}")
            });
            if (text.Any(value => value > 127)) throw new FormatException("Wire fixtures must be ASCII.");
            transmissions.Add(new WireTransmission(line[0], Encoding.ASCII.GetBytes(text)));
        }
        return transmissions;
    }
}

internal sealed record WireTransmission(char Sender, byte[] Data);
