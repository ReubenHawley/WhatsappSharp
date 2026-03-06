using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class PairingCoordinator(
    IWhatsappAuthAdapter authAdapter,
    ILifecycleStateStore lifecycleStateStore,
    ISessionRepository sessionRepository,
    IPairingQrPresentationStore pairingQrPresentationStore,
    TimeProvider timeProvider)
{
    public async ValueTask<PairingCodePayload> GetPairingCodeAsync(CancellationToken cancellationToken)
    {
        EnsurePairingState();

        var currentPayload = pairingQrPresentationStore.Current;

        if (currentPayload is not null && currentPayload.ExpiresAtUtc > timeProvider.GetUtcNow())
        {
            return currentPayload;
        }

        var nextPayload = await authAdapter.RequestPairingCodeAsync(cancellationToken);
        lifecycleStateStore.TransitionTo(LifecycleState.QrCodeAvailable, timeProvider.GetUtcNow(), BuildReason(currentPayload));
        await pairingQrPresentationStore.PresentAsync(nextPayload, cancellationToken);

        return nextPayload;
    }

    public PairingCodePayload GetCurrentPairingCode()
    {
        EnsurePairingState();

        var currentPayload = pairingQrPresentationStore.Current;

        if (currentPayload is null || currentPayload.ExpiresAtUtc <= timeProvider.GetUtcNow())
        {
            throw new InvalidOperationException("No active pairing QR code is currently available.");
        }

        return currentPayload;
    }

    public async ValueTask<LifecycleState> CompletePairingAsync(CancellationToken cancellationToken)
    {
        var activePayload = GetCurrentPairingCode();
        var linkedSession = await authAdapter.WaitForPairingLinkAsync(cancellationToken);
        var createdAtUtc = timeProvider.GetUtcNow();

        await sessionRepository.SaveAsync(
            new DeviceSession(
                linkedSession.SessionId,
                linkedSession.SessionMaterial,
                createdAtUtc,
                null,
                linkedSession.AuthenticatedAtUtc,
                DeviceSessionStatus.Authenticated),
            cancellationToken);

        await pairingQrPresentationStore.ClearAsync(cancellationToken);

        lifecycleStateStore.TransitionTo(
            LifecycleState.SyncingInitialData,
            timeProvider.GetUtcNow(),
            $"Pairing succeeded using QR {activePayload.Payload}; preparing initial sync.");

        return lifecycleStateStore.CurrentState;
    }

    private void EnsurePairingState()
    {
        if (lifecycleStateStore.CurrentState is not LifecycleState.PairingRequired and not LifecycleState.QrCodeAvailable)
        {
            throw new InvalidOperationException(
                $"Pairing QR codes are only available while pairing. Current lifecycle state is {lifecycleStateStore.CurrentState}.");
        }
    }

    private static string BuildReason(PairingCodePayload? currentPayload) =>
        currentPayload is null
            ? "Generated initial pairing QR code."
            : "Refreshed expired pairing QR code.";
}
