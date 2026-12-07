using LIM.SharedKernel.Serialization;
using Rebus.Bus;
using Rebus.Config;
using Rebus.Serialization;
using Rebus.Serialization.Custom;
using Rebus.Serialization.Json;
using Rebus.Topic;

namespace LIM.SharedKernel.Rebus;

public static class LimRebusSerialization
{
    public static void Configure(StandardConfigurer<ISerializer> serialization)
    {
        var types = typeof(RebusMessage).Assembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && typeof(RebusMessage).IsAssignableFrom(t))
            .ToArray();
        serialization.UseSystemJson(LimJson.Options);
        // Читаем прежние короткие имена и стандартные имена Rebus из старого LisAdapter.
        serialization.UseCustomMessageTypeNames().AddWithShortNames(types).AllowFallbackToDefaultConvention();
    }

    public static void ConfigureTopics(OptionsConfigurer options) =>
        options.Register<ITopicNameConvention>(_ => new CustomTopicNameConvention());

    public static async Task SubscribeAsync(IBus bus, Type type)
    {
        await bus.Subscribe(type);
        // Совместимость с публикациями старого LisAdapter со стандартной темой Rebus.
        var legacyTopic = new DefaultTopicNameConvention().GetTopic(type);
        if (legacyTopic != type.Name) await bus.Advanced.Topics.Subscribe(legacyTopic);
    }
}
