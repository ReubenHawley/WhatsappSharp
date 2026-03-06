using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.UnitTests;

public sealed class OutboundPolicyEvaluatorTests
{
    [Fact]
    public void Evaluate_WhenLifecycleIsNotReady_Denies()
    {
        var lifecycle = CreateLifecycleStore(LifecycleState.PairingRequired);
        var sut = CreateEvaluator(lifecycle, new OutboundPolicyOptions(), new StubRateGuard(OutboundRateGuardDecision.Allow()));

        var decision = sut.Evaluate(new SendMessageRequest("chat-1", "Hello"));

        Assert.False(decision.IsAllowed);
        Assert.Equal("Outbound sends require lifecycle state Ready.", decision.Reason);
    }

    [Fact]
    public void Evaluate_WhenChatIsBlocked_Denies()
    {
        var lifecycle = CreateLifecycleStore(LifecycleState.Ready);
        var sut = CreateEvaluator(
            lifecycle,
            new OutboundPolicyOptions { BlocklistChatIds = ["chat-1"] },
            new StubRateGuard(OutboundRateGuardDecision.Allow()));

        var decision = sut.Evaluate(new SendMessageRequest("chat-1", "Hello"));

        Assert.False(decision.IsAllowed);
        Assert.Equal("Chat is blocked by outbound policy.", decision.Reason);
    }

    [Fact]
    public void Evaluate_WhenConfirmationIsRequired_RequiresConfirmation()
    {
        var lifecycle = CreateLifecycleStore(LifecycleState.Ready);
        var sut = CreateEvaluator(
            lifecycle,
            new OutboundPolicyOptions { ConfirmationRequiredChatIds = ["chat-1"] },
            new StubRateGuard(OutboundRateGuardDecision.Allow()));

        var decision = sut.Evaluate(new SendMessageRequest("chat-1", "Hello"));

        Assert.False(decision.IsAllowed);
        Assert.True(decision.RequiresConfirmation);
        Assert.Equal("Outbound send requires explicit confirmation for this chat.", decision.Reason);
    }

    [Fact]
    public void Evaluate_WhenRateGuardRejects_Denies()
    {
        var lifecycle = CreateLifecycleStore(LifecycleState.Ready);
        var sut = CreateEvaluator(
            lifecycle,
            new OutboundPolicyOptions(),
            new StubRateGuard(OutboundRateGuardDecision.Deny("Outbound rate guard rejected the send.")));

        var decision = sut.Evaluate(new SendMessageRequest("chat-1", "Hello"));

        Assert.False(decision.IsAllowed);
        Assert.Equal("Outbound rate guard rejected the send.", decision.Reason);
    }

    [Fact]
    public void Evaluate_WhenReadyAndConfirmed_Allows()
    {
        var lifecycle = CreateLifecycleStore(LifecycleState.Ready);
        var sut = CreateEvaluator(
            lifecycle,
            new OutboundPolicyOptions
            {
                AllowlistChatIds = ["chat-1"],
                ConfirmationRequiredChatIds = ["chat-1"]
            },
            new StubRateGuard(OutboundRateGuardDecision.Allow()));

        var decision = sut.Evaluate(new SendMessageRequest("chat-1", "Hello", Confirmed: true));

        Assert.True(decision.IsAllowed);
        Assert.False(decision.RequiresConfirmation);
    }

    private static ConfigurableOutboundSafetyPolicyEvaluator CreateEvaluator(
        ILifecycleStateStore lifecycleStateStore,
        OutboundPolicyOptions options,
        IOutboundRateGuard outboundRateGuard) =>
        new(
            Options.Create(options),
            lifecycleStateStore,
            outboundRateGuard);

    private static InMemoryLifecycleStateStore CreateLifecycleStore(LifecycleState state)
    {
        var store = new InMemoryLifecycleStateStore();

        if (state != LifecycleState.Uninitialized)
        {
            store.TransitionTo(state, DateTimeOffset.UtcNow, "Test setup");
        }

        return store;
    }

    private sealed class StubRateGuard(OutboundRateGuardDecision decision) : IOutboundRateGuard
    {
        public OutboundRateGuardDecision Evaluate(SendMessageRequest request) => decision;
    }
}
