using System.Text.Json;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;

namespace LIM.ConnectorHost.Persistence;

/// <summary>
/// Локальное JSON-хранилище конфигурации коннекторов.
/// Используется для восстановления при запуске и офлайн-режима.
/// Запись атомарная (temp file + rename).
/// </summary>
public class LocalConfigStore
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private readonly JsonSerializerOptions _jsonSettings = LimJson.CreateLocalConfigOptions();
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private LocalHostConfig? _cached;

    public LocalConfigStore(string filePath)
    {
        _filePath = filePath;
    }

    /// <summary>
    /// Загружает конфигурацию из файла.
    /// </summary>
    public async Task<LocalHostConfig?> LoadAsync()
    {
        await _ioLock.WaitAsync();
        try
        {
            lock (_lock)
            {
                if (_cached != null) return _cached;
            }

            if (!File.Exists(_filePath)) return null;

            try
            {
                var json = await File.ReadAllTextAsync(_filePath);
                var config = JsonSerializer.Deserialize<LocalHostConfig>(json, _jsonSettings);
                if (config?.Instruments is null || config.Instruments.Any(item => item is null))
                    throw new JsonException("Ожидался список конфигураций.");
                lock (_lock) { _cached = config; }
                return config;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                throw new IOException($"Cannot load connector configuration from {_filePath}; original file retained.", ex);
            }
        }
        finally { _ioLock.Release(); }
    }

    /// <summary>
    /// Сохраняет конфигурацию в файл атомарно.
    /// </summary>
    public async Task SaveAsync(string hostId, IEnumerable<IConnectorConfiguration> instruments)
    {
        ArgumentNullException.ThrowIfNull(instruments);
        var config = new LocalHostConfig
        {
            HostId = hostId,
            Instruments = instruments.Select(ConnectorConfigurationData.From).ToList()
        };

        var tempPath = _filePath + ".tmp";
        await _ioLock.WaitAsync();
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
            Directory.CreateDirectory(directory!);
            var json = JsonSerializer.Serialize(config, _jsonSettings);
            await File.WriteAllTextAsync(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);

            lock (_lock)
            {
                _cached = config;
            }
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* ignore */ }
            }
            throw;
        }
        finally { _ioLock.Release(); }
    }

    /// <summary>
    /// Очищает кэш.
    /// </summary>
    public void InvalidateCache()
    {
        lock (_lock)
        {
            _cached = null;
        }
    }
}

/// <summary>
/// Формат локальной конфигурации.
/// </summary>
public class LocalHostConfig
{
    public string HostId { get; set; } = "";
    public List<ConnectorConfigurationData> Instruments { get; set; } = [];
}
