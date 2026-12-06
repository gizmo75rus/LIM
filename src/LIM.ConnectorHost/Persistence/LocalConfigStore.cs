using LIM.SharedKernel.Contracts;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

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
    private readonly JsonSerializerSettings _jsonSettings;

    private LocalHostConfig? _cached;

    public LocalConfigStore(string filePath)
    {
        _filePath = filePath;
        _jsonSettings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.Indented
        };
    }

    /// <summary>
    /// Загружает конфигурацию из файла.
    /// </summary>
    public async Task<LocalHostConfig?> LoadAsync()
    {
        lock (_lock)
        {
            if (_cached != null) return _cached;
        }

        if (!File.Exists(_filePath))
        {
            return null;
        }

        try
        {
            var json = await File.ReadAllTextAsync(_filePath);
            var config = JsonConvert.DeserializeObject<LocalHostConfig>(json, _jsonSettings);
            lock (_lock)
            {
                _cached = config;
            }
            return config;
        }
        catch (Exception ex)
        {
            // Если файл повреждён — возвращаем null, хост запустится без конфигурации
            Console.Error.WriteLine($"Error loading config from {_filePath}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Сохраняет конфигурацию в файл атомарно.
    /// </summary>
    public async Task SaveAsync(string hostId, IEnumerable<IConnectorConfiguration> instruments)
    {
        var config = new LocalHostConfig
        {
            HostId = hostId,
            Instruments = instruments.ToList()
        };

        var tempPath = _filePath + ".tmp";
        try
        {
            var json = JsonConvert.SerializeObject(config, _jsonSettings);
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
    public List<IConnectorConfiguration> Instruments { get; set; } = [];
}
