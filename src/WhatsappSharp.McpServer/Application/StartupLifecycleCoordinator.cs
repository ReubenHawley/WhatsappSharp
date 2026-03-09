using Microsoft.Extensions.Logging;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class StartupLifecycleCoordinator(
    ILifecycleStateStore lifecycleStateStore,
    IWhatsappAuthAdapter authAdapter,
    TimeProvider timeProvider,
    ILogger<StartupLifecycleCoordinator> logger)
{
    public async ValueTask<LifecycleState> StartAsync(CancellationToken cancellationToken)
    {
        if (lifecycleStateStore.CurrentState != LifecycleState.Uninitialized)
        {
            throw new InvalidOperationException(
                $"Startup can only run from {LifecycleState.Uninitialized}, but current state is {lifecycleStateStore.CurrentState}.");
        }

        TransitionTo(LifecycleState.Starting, "Application startup initiated");

        var hasPersistedSession = await authAdapter.HasPersistedSessionAsync(cancellationToken);

        return hasPersistedSession
            ? TransitionTo(LifecycleState.RestoringSession, "Persisted session found; restoring session.")
            : TransitionTo(LifecycleState.PairingRequired, "No persisted session found; pairing is required.");
    }

    private LifecycleState TransitionTo(LifecycleState nextState, string reason)
    {
        var transition = lifecycleStateStore.TransitionTo(nextState, timeProvider.GetUtcNow(), reason);

        logger.LogInformation(
            "Lifecycle transition {PreviousState} -> {CurrentState}. Reason: {Reason}",
            transition.PreviousState,
            transition.CurrentState,
            transition.Reason);

        return transition.CurrentState;
    }
}
