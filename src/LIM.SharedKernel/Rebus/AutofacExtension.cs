using System.Reflection;
using Autofac;
using Rebus.Bus;
using Rebus.Handlers;

namespace LIM.SharedKernel.Rebus;

public static class AutofacExtension
{
    public static async Task UseRebus(this ILifetimeScope lifetimeScope, params Assembly[] handlerAssemblies)
    {
        var bus = lifetimeScope.Resolve<IBus>();
        var messageTypes = handlerAssemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.IsClass && !t.IsAbstract)
            .SelectMany(t => t.GetInterfaces())
            .Where(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IHandleMessages<>))
            .Select(t => t.GenericTypeArguments[0])
            .Distinct();
        foreach (var type in messageTypes) await LimRebusSerialization.SubscribeAsync(bus, type);
        bus.Advanced.Workers.SetNumberOfWorkers(1);
    }
}
