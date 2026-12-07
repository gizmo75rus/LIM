using System.Text.Json;
using System.Text.Json.Serialization;

namespace LIM.SharedKernel.Serialization;

/// <summary>Общий формат JSON для сообщений и сохраняемых данных LIM.</summary>
public static class LimJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    // Сохраняет прежний формат LisAdapter, включая null и числовые перечисления.
    public static JsonSerializerOptions CreateOptions() => new(JsonSerializerDefaults.Web);

    public static JsonSerializerOptions CreateLocalConfigOptions() => new(Options)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };
}
