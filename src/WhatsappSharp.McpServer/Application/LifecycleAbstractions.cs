using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public interface ILifecycleStateStore
{
    LifecycleState CurrentState { get; }

    IReadOnlyList<LifecycleTransition> Transitions { get; }

    LifecycleTransition TransitionTo(LifecycleState nextState, DateTimeOffset transitionedAtUtc, string reason);
}
