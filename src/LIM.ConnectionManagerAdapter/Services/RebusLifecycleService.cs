using Autofac;
using LIM.SharedKernel.Rebus;
using Rebus.Bus;

namespace LIM.ConnectionManagerAdapter.Services;

public sealed class RebusLifecycleService(ILifetimeScope scope) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => scope.UseRebus(typeof(HostStatusReportHandler).Assembly);
    public Task StopAsync(CancellationToken cancellationToken)
    {
        scope.Resolve<IBus>().Advanced.Workers.SetNumberOfWorkers(0);
        return Task.CompletedTask;
    }
}
