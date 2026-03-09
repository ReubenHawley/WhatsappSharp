using Microsoft.Extensions.Logging;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class LifecycleTransitionService(
    ILifecycleStateStore lifecycleStateStore,
    ILifecycleEventRepository lifecycleEventRepository,
    TimeProvider timeProvider,
    ILogger<LifecycleTransitionService> logger)
{
    public LifecycleState CurrentState => lifecycleStateStore.CurrentState;

    public IReadOnlyList<LifecycleTransition> Transitions => lifecycleStateStore.Transitions;

    public async ValueTask<LifecycleState> TransitionAsync(
        LifecycleState nextState,
        string reason,
        CancellationToken cancellationToken,
        DateTimeOffset? occurredAtUtc = null)
    {
        var transition = lifecycleStateStore.TransitionTo(
            nextState,
            occurredAtUtc ?? timeProvider.GetUtcNow(),
            reason);

        logger.LogInformation(
            "Lifecycle transition {PreviousState} -> {CurrentState}. Reason: {Reason}",
            transition.PreviousState,
            transition.CurrentState,
            transition.Reason);

        await lifecycleEventRepository.AppendAsync(
            new LifecycleEventRecord(
                0,
                transition.PreviousState,
                transition.CurrentState,
                transition.TransitionedAtUtc,
                transition.Reason),
            cancellationToken);

        return transition.CurrentState;
    }
}
