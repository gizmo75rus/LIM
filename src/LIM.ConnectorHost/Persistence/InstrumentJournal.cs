using System.Text.Json;
using LIM.SharedKernel.Serialization;

namespace LIM.ConnectorHost.Persistence;

public sealed record JournalEntry(Guid Id, string Kind, string Fingerprint, string PayloadHash, DateTimeOffset CreatedAt, JsonElement Data);

/// <summary>Локальный журнал: fsync до публикации записи, атомарная замена файлов состояния.
/// Каталог принадлежит одному процессу ConnectorHost. Данные не удаляются автоматически.</summary>
public sealed class InstrumentJournal : IDisposable
{
    private readonly string _root;
    private readonly FileStream _ownership;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, JournalEntryInfo> _index = new();
    private sealed record JournalEntryInfo(string Path, string Kind, string Fingerprint, DateTimeOffset CreatedAt);

    public InstrumentJournal(string directory)
    {
        _root = Path.GetFullPath(directory);
        Directory.CreateDirectory(_root);
        _ownership = new FileStream(Path.Combine(_root, ".owner"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*.json"))
            {
                var entry = JsonSerializer.Deserialize<JournalEntry>(File.ReadAllText(file), LimJson.Options)
                    ?? throw new IOException($"Empty journal entry: {file}");
                if (entry.PayloadHash != InstrumentIdentity.Hash(JsonSerializer.Serialize(entry.Data, LimJson.Options)) || Path.GetFileName(file) != Key(entry.Kind, entry.Id) + ".json")
                    throw new IOException($"Invalid journal entry: {file}");
                _index[Key(entry.Kind, entry.Id)] = new(file, entry.Kind, entry.Fingerprint, entry.CreatedAt);
            }
        }
        catch { _ownership.Dispose(); throw; }
    }

    public async Task<bool> AppendAsync(string kind, Guid id, object data, string? fingerprint = null, CancellationToken ct = default)
    {
        var key = Key(kind, id);
        var json = JsonSerializer.SerializeToElement(data, data.GetType(), LimJson.Options);
        fingerprint ??= InstrumentIdentity.Hash(json.GetRawText());
        await _gate.WaitAsync(ct);
        try
        {
            if (_index.TryGetValue(key, out var existing))
            {
                if (existing.Fingerprint != fingerprint) throw new InvalidOperationException("Journal identity reused with different content.");
                return false;
            }
            var entry = new JournalEntry(id, kind, fingerprint, InstrumentIdentity.Hash(JsonSerializer.Serialize(json, LimJson.Options)), DateTimeOffset.UtcNow, json);
            var path = Path.Combine(_root, key + ".json");
            await WriteAtomicAsync(path, entry, ct);
            _index[key] = new(path, kind, fingerprint, entry.CreatedAt);
            return true;
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<JournalEntry>> ReadAsync(string? kind = null, bool pendingOnly = false, CancellationToken ct = default,
        IReadOnlySet<string>? kinds = null, int limit = int.MaxValue)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var entries = new List<JournalEntry>();
            foreach (var item in _index.Values.Where(x => (kind == null || x.Kind == kind) && (kinds == null || kinds.Contains(x.Kind))).OrderBy(x => x.CreatedAt))
            {
                if (pendingOnly && File.Exists(item.Path + ".sent")) continue;
                entries.Add(JsonSerializer.Deserialize<JournalEntry>(await File.ReadAllTextAsync(item.Path, ct), LimJson.Options)!);
                if (entries.Count >= limit) break;
            }
            return entries;
        }
        finally { _gate.Release(); }
    }

    public Task MarkSentAsync(JournalEntry entry, CancellationToken ct = default) =>
        WriteAtomicAsync(Path.Combine(_root, Key(entry.Kind, entry.Id) + ".json.sent"), new { entry.Id, SentAt = DateTimeOffset.UtcNow }, ct);

    public async Task RequeueAsync(string kind, Guid id, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var marker = Path.Combine(_root, Key(kind, id) + ".json.sent");
            if (File.Exists(marker)) File.Delete(marker);
        }
        finally { _gate.Release(); }
    }

    public async Task SaveStateAsync<T>(Guid key, T state, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { await WriteAtomicAsync(Path.Combine(_root, "state-" + Key(typeof(T).Name, key) + ".state"), state!, ct); }
        finally { _gate.Release(); }
    }

    public async Task<T?> LoadStateAsync<T>(Guid key, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var path = Path.Combine(_root, "state-" + Key(typeof(T).Name, key) + ".state");
            if (!File.Exists(path)) return default;
            var state = JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path, ct), LimJson.Options);
            if (state is null) throw new IOException($"Empty journal state: {path}");
            return state;
        }
        finally { _gate.Release(); }
    }

    private static string Key(string kind, Guid id)
    {
        if (id == Guid.Empty || string.IsNullOrEmpty(kind) || kind.Any(ch => !char.IsAsciiLetterOrDigit(ch)))
            throw new ArgumentException("Invalid journal identity.");
        return kind + "-" + id.ToString("N");
    }

    private static async Task WriteAtomicAsync(string target, object value, CancellationToken ct)
    {
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, value, value.GetType(), LimJson.Options, ct);
                await stream.FlushAsync(ct);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public void Dispose() { _ownership.Dispose(); _gate.Dispose(); }
}
