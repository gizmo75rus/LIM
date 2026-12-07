using System.Security.Cryptography;
using System.Text;

namespace LIM.SharedKernel.Serialization;

public static class InstrumentIdentity
{
    public static Guid Create(params string[] parts) => new(SHA256.HashData(
        Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(parts))).AsSpan(0, 16));
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
