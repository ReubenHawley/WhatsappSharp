using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class StartupLifecycleCoordinator(
    ILifecycleStateStore lifecycleStateStore,
    LifecycleTransitionService lifecycleTransitionService,
    ISessionRepository sessionRepository,
    TimeProvider timeProvider)
{
    public async ValueTask<LifecycleState> StartAsync(CancellationToken cancellationToken)
    {
        if (lifecycleStateStore.CurrentState != LifecycleState.Uninitialized)
        {
            throw new InvalidOperationException(
                $"Startup can only run from {LifecycleState.Uninitialized}, but current state is {lifecycleStateStore.CurrentState}.");
        }

        await lifecycleTransitionService.TransitionAsync(
            LifecycleState.Starting,
            "Application startup initiated",
            cancellationToken);

        var sessionLoadResult = await sessionRepository.LoadAsync(cancellationToken);

        if (sessionLoadResult.IsInvalid)
        {
            return await lifecycleTransitionService.TransitionAsync(
                LifecycleState.ReauthRequired,
                $"Persisted session is invalid: {sessionLoadResult.FailureReason ?? "Unknown failure"}.",
                cancellationToken);
        }

        if (sessionLoadResult.Session is null)
        {
            return await lifecycleTransitionService.TransitionAsync(
                LifecycleState.PairingRequired,
                "No persisted session found; pairing is required.",
                cancellationToken);
        }

        var restoredAtUtc = timeProvider.GetUtcNow();
        await sessionRepository.SaveAsync(
            sessionLoadResult.Session with
            {
                RestoredAtUtc = restoredAtUtc,
                Status = DeviceSessionStatus.Restored
            },
            cancellationToken);

        return await lifecycleTransitionService.TransitionAsync(
            LifecycleState.RestoringSession,
            "Persisted session found; restoring session.",
            cancellationToken,
            restoredAtUtc);
    }
}
