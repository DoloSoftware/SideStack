namespace SideStack.Runtime;

public sealed class CompatibilityInitializationHostedService(
    CompatibilityBootstrapper bootstrapper,
    CompatibilityStartupState startupState) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        return bootstrapper.InitializeAsync(startupState, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
