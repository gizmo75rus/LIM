using System.Globalization;

namespace LIM.Connector.Protocols.Astm;

internal static class AstmControlCharacters
{
    public const char SOH = '\u0001'; // 0x01 — начало заголовка, запрещён в полезной части LIS01
    public const char STX = '\u0002'; // 0x02 — начало кадра
    public const char ETX = '\u0003'; // 0x03 — конец последнего кадра записи
    public const char EOT = '\u0004'; // 0x04 — завершение передачи / запрос прерывания получателем
    public const char ENQ = '\u0005'; // 0x05 — запрос передачи
    public const char ACK = '\u0006'; // 0x06 — положительное подтверждение
    public const char NAK = '\u0015'; // 0x15 — отрицательное подтверждение
    public const char DLE = '\u0010'; // 0x10 — экранирование канала, запрещён в полезной части LIS01
    public const char DC1 = '\u0011'; // 0x11 — управление устройством 1
    public const char DC2 = '\u0012'; // 0x12 — управление устройством 2
    public const char DC3 = '\u0013'; // 0x13 — управление устройством 3
    public const char DC4 = '\u0014'; // 0x14 — управление устройством 4
    public const char SYN = '\u0016'; // 0x16 — синхронизация, запрещён в полезной части LIS01
    public const char ETB = '\u0017'; // 0x17 — конец промежуточного кадра записи
    public const char CR = '\u000D'; // 0x0D — конец записи / часть хвоста кадра
    public const char LF = '\u000A'; // 0x0A — последний символ кадра
}

internal sealed record AstmFrame(int Number, byte[] Payload, bool IsFinal, byte[] Raw);

/// <summary>LIS01 §8.3/8.6. This codec operates on wire bytes and has no connection or timer state.</summary>
internal static class AstmFrameCodec
{
    public const int MaxPayloadLength = 63993;
    public const int OverheadLength = 7;

    public static bool IsRestricted(byte value) => (char)value is AstmControlCharacters.SOH or AstmControlCharacters.STX
        or AstmControlCharacters.ETX or AstmControlCharacters.EOT or AstmControlCharacters.ENQ or AstmControlCharacters.ACK
        or AstmControlCharacters.LF or AstmControlCharacters.DLE or AstmControlCharacters.DC1 or AstmControlCharacters.DC2
        or AstmControlCharacters.DC3 or AstmControlCharacters.DC4 or AstmControlCharacters.NAK or AstmControlCharacters.SYN or AstmControlCharacters.ETB;

    public static byte[] Encode(int number, ReadOnlySpan<byte> payload, bool final)
    {
        if (number is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(number));
        if (payload.Length > MaxPayloadLength) throw new ArgumentOutOfRangeException(nameof(payload));
        foreach (var value in payload) if (IsRestricted(value)) throw new FormatException("Restricted LIS01 character in payload.");
        var wire = new byte[payload.Length + OverheadLength];
        wire[0] = (byte)AstmControlCharacters.STX;
        wire[1] = (byte)('0' + number);
        payload.CopyTo(wire.AsSpan(2));
        wire[^5] = (byte)(final ? AstmControlCharacters.ETX : AstmControlCharacters.ETB);
        var checksum = Checksum(wire.AsSpan(1, wire.Length - 5));
        wire[^4] = (byte)checksum[0]; wire[^3] = (byte)checksum[1];
        wire[^2] = (byte)AstmControlCharacters.CR; wire[^1] = (byte)AstmControlCharacters.LF;
        return wire;
    }

    public static bool TryDecode(ReadOnlySpan<byte> wire, int maxPayload, bool validateChecksum, out AstmFrame? frame, out string? error)
    {
        frame = null;
        error = "Invalid LIS01 frame.";
        if (wire.Length < OverheadLength || wire.Length > Math.Min(maxPayload, MaxPayloadLength) + OverheadLength
            || wire[0] != AstmControlCharacters.STX || wire[^2] != AstmControlCharacters.CR || wire[^1] != AstmControlCharacters.LF
            || (wire[^5] != AstmControlCharacters.ETB && wire[^5] != AstmControlCharacters.ETX)
            || wire[1] < '0' || wire[1] > '7') return false;
        if (!IsHex(wire[^4]) || !IsHex(wire[^3])) return false;
        var checksum = Checksum(wire.Slice(1, wire.Length - 5));
        if (validateChecksum && (wire[^4] != checksum[0] || wire[^3] != checksum[1])) { error = "Invalid ASTM checksum."; return false; }
        var payload = wire.Slice(2, wire.Length - OverheadLength);
        foreach (var value in payload) if (IsRestricted(value)) return false;
        frame = new AstmFrame(wire[1] - '0', payload.ToArray(), wire[^5] == AstmControlCharacters.ETX, wire.ToArray());
        error = null;
        return true;
    }

    private static bool IsHex(byte value) => value is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'F';
    public static string Checksum(ReadOnlySpan<byte> bytes)
    {
        var total = 0;
        foreach (var value in bytes) total = (total + value) & 255;
        return total.ToString("X2", CultureInfo.InvariantCulture);
    }
}
