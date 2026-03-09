using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class StartupLifecycleHostedService(
    ICanonicalStoreMigrator canonicalStoreMigrator,
    StartupLifecycleCoordinator startupLifecycleCoordinator,
    PairingCoordinator pairingCoordinator,
    InitialSyncCoordinator initialSyncCoordinator,
    LifecycleTransitionService lifecycleTransitionService,
    ILifecycleStateStore lifecycleStateStore,
    ILogger<StartupLifecycleHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            logger.LogInformation("Initializing canonical store.");
            await canonicalStoreMigrator.InitializeAsync(cancellationToken);
            logger.LogInformation("Canonical store initialized.");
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
            await lifecycleTransitionService.TransitionAsync(
                LifecycleState.Faulted,
                ex.Message,
                CancellationToken.None);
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
