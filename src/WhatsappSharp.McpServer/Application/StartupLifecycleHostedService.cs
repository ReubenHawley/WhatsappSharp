using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class StartupLifecycleHostedService(
    ICanonicalStoreMigrator canonicalStoreMigrator,
    StartupLifecycleCoordinator startupLifecycleCoordinator,
    PairingCoordinator pairingCoordinator,
    InitialSyncCoordinator initialSyncCoordinator,
    ILifecycleStateStore lifecycleStateStore,
    ILogger<StartupLifecycleHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await canonicalStoreMigrator.InitializeAsync(cancellationToken);
            var finalState = await startupLifecycleCoordinator.StartAsync(cancellationToken);

            if (finalState == LifecycleState.PairingRequired)
            {
                var pairingPayload = await pairingCoordinator.GetPairingCodeAsync(cancellationToken);
                logger.LogInformation(
                    "Pairing QR is available until {ExpiresAtUtc} with payload {Payload}",
                    pairingPayload.ExpiresAtUtc,
                    pairingPayload.Payload);
            }
            else if (finalState == LifecycleState.RestoringSession)
            {
                await initialSyncCoordinator.RunAsync(cancellationToken);
            }

            logger.LogInformation("Startup lifecycle completed in state {LifecycleState}", lifecycleStateStore.CurrentState);
        }
        catch (Exception ex)
        {
            lifecycleStateStore.TransitionTo(LifecycleState.Faulted, DateTimeOffset.UtcNow, ex.Message);
            logger.LogError(ex, "Startup lifecycle failed.");
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Host shutdown requested while in state {LifecycleState}", lifecycleStateStore.CurrentState);
        return Task.CompletedTask;
    }
}
