using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Persistence;
using Microsoft.EntityFrameworkCore;
using Rebus.Messages;
using Rebus.Pipeline;

namespace LIM.LisAdapter.Messaging;

public sealed class IncomingArchiveStep(IServiceScopeFactory scopes, TimeProvider clock) : IIncomingStep
{
    public static string GetKey(TransportMessage message)
    {
        message.Headers.TryGetValue(Headers.MessageId, out var id);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id ?? ""))) + ":" +
               Convert.ToHexString(SHA256.HashData(message.Body));
    }

    public async Task Process(IncomingStepContext context, Func<Task> next)
    {
        var message = context.Load<TransportMessage>();
        var key = GetKey(message);
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdapterDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await DatabaseLock.AcquireAsync(db, key, CancellationToken.None);
            if (!await db.IncomingMessages.AnyAsync(x => x.Key == key))
            {
                db.IncomingMessages.Add(new IncomingTransportMessage
                {
                    Key = key, Headers = JsonSerializer.Serialize(message.Headers, JsonDefaults.Options),
                    Body = message.Body.ToArray(), StoredAt = clock.GetUtcNow()
                });
                await db.SaveChangesAsync();
            }
            await tx.CommitAsync();
        }

        try
        {
            await next();
            await UpdateAsync(key, null);
        }
        catch (Exception exception)
        {
            await UpdateAsync(key, exception.GetType().Name);
            throw; // Rebus выполняет повторы, затем перемещает сообщение в error queue.
        }
    }

    private async Task UpdateAsync(string key, string? error)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdapterDbContext>();
        var entry = await db.IncomingMessages.SingleAsync(x => x.Key == key);
        entry.LastError = error;
        if (error is null) entry.ProcessedAt = clock.GetUtcNow();
        await db.SaveChangesAsync();
    }
}
