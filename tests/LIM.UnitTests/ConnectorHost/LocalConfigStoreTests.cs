using System.Text.Json;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Messages;

namespace LIM.UnitTests.ConnectorHost;

[Trait("Category", "Unit")]
public sealed class LocalConfigStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lim-json-tests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_directory, "nested", "connector-host.json");

    [Fact]
    public async Task Load_ReadsPreviousCamelCaseFormatWithConcreteConfigurations()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Serialization", "legacy-local-config.json"), FilePath);
        var config = await new LocalConfigStore(FilePath).LoadAsync();
        Assert.Equal("legacy-host", config!.HostId);
        var instrument = Assert.Single(config.Instruments);
        Assert.Equal("MIURA", instrument.AnalyzerName);
        Assert.Equal(TimeSpan.FromSeconds(90), instrument.ExportInterval);
        Assert.Equal("192.168.1.20", instrument.HostAddress);
    }

    [Fact]
    public async Task Save_RestoresAfterRestartAndCreatesParentDirectory()
    {
        var instrument = new ConnectorConfigurationData
        {
            ConsumerInstrumentId = Guid.NewGuid(), Port = 5000, SystemName = "ЛИС",
            ExportInterval = TimeSpan.FromMilliseconds(12345)
        };
        await new LocalConfigStore(FilePath).SaveAsync("host-id", new[] { instrument });
        var restored = await new LocalConfigStore(FilePath).LoadAsync();
        Assert.Equal("host-id", restored!.HostId);
        Assert.Equal(instrument, Assert.Single(restored.Instruments));
        Assert.False(File.Exists(FilePath + ".tmp"));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(FilePath));
        Assert.Equal("host-id", document.RootElement.GetProperty("hostId").GetString());
        Assert.False(document.RootElement.TryGetProperty("$type", out _));
    }

    [Fact]
    public async Task ConcurrentSaves_LeaveCompleteReadableFile()
    {
        var store = new LocalConfigStore(FilePath);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(index => store.SaveAsync("host-" + index, Array.Empty<ConnectorConfigurationData>())));
        var restored = await new LocalConfigStore(FilePath).LoadAsync();
        Assert.StartsWith("host-", restored!.HostId);
        Assert.Empty(restored.Instruments);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task MalformedFile_IsNotOverwrittenByReading()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, "broken-json");
        await Assert.ThrowsAsync<IOException>(() => new LocalConfigStore(FilePath).LoadAsync());
        Assert.Equal("broken-json", await File.ReadAllTextAsync(FilePath));
    }

    public void Dispose()
    {
        var target = Path.GetFullPath(_directory);
        var parent = Path.GetFullPath(Path.GetTempPath());
        if (!target.StartsWith(parent, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(target).StartsWith("lim-json-tests-", StringComparison.Ordinal))
            throw new InvalidOperationException("Некорректный путь временного каталога тестов.");
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
