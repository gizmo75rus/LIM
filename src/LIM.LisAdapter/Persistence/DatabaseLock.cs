using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace LIM.LisAdapter.Persistence;

public static class DatabaseLock
{
    // Транзакционная блокировка действует между экземплярами адаптера.
    public static Task AcquireAsync(AdapterDbContext db, string key, CancellationToken ct)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var lockId = BinaryPrimitives.ReadInt64BigEndian(hash);
        return db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", ct);
    }
}
