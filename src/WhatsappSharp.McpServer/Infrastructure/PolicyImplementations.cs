using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Infrastructure;

public sealed class ConfigurableOutboundSafetyPolicyEvaluator(
    IOptions<OutboundPolicyOptions> options,
    ILifecycleStateStore lifecycleStateStore,
    IOutboundRateGuard outboundRateGuard) : ISafetyPolicyEvaluator
{
    private readonly HashSet<string> _allowlist = new(options.Value.AllowlistChatIds, StringComparer.Ordinal);
    private readonly HashSet<string> _blocklist = new(options.Value.BlocklistChatIds, StringComparer.Ordinal);
    private readonly HashSet<string> _confirmationRequired = new(options.Value.ConfirmationRequiredChatIds, StringComparer.Ordinal);

    public OutboundPolicyDecision Evaluate(SendMessageRequest request)
    {
        if (lifecycleStateStore.CurrentState != LifecycleState.Ready)
        {
            return OutboundPolicyDecision.Deny("Outbound sends require lifecycle state Ready.");
        }

        if (_blocklist.Contains(request.ChatId))
        {
            return OutboundPolicyDecision.Deny("Chat is blocked by outbound policy.");
        }

        if (_allowlist.Count > 0 && !_allowlist.Contains(request.ChatId))
        {
            return OutboundPolicyDecision.Deny("Chat is not allowlisted for outbound sends.");
        }

        var rateGuardDecision = outboundRateGuard.Evaluate(request);

        if (!rateGuardDecision.IsAllowed)
        {
            return OutboundPolicyDecision.Deny(rateGuardDecision.Reason);
        }

        if (_confirmationRequired.Contains(request.ChatId) && !request.Confirmed)
        {
            return OutboundPolicyDecision.RequireConfirmation("Outbound send requires explicit confirmation for this chat.");
        }

        return OutboundPolicyDecision.Allow();
    }
}

public sealed class SlidingWindowOutboundRateGuard(
    IOptions<OutboundPolicyOptions> options,
    TimeProvider timeProvider) : IOutboundRateGuard
{
    private readonly Lock _lock = new();
    private readonly Queue<DateTimeOffset> _recentSends = new();

    public OutboundRateGuardDecision Evaluate(SendMessageRequest request)
    {
        if (options.Value.MaxMessagesPerMinute <= 0)
        {
            return OutboundRateGuardDecision.Allow();
        }

        lock (_lock)
        {
            var cutoff = timeProvider.GetUtcNow().AddMinutes(-1);

            while (_recentSends.Count > 0 && _recentSends.Peek() < cutoff)
            {
                _recentSends.Dequeue();
            }

            if (_recentSends.Count >= options.Value.MaxMessagesPerMinute)
            {
                return OutboundRateGuardDecision.Deny("Outbound rate guard rejected the send.");
            }

            _recentSends.Enqueue(timeProvider.GetUtcNow());
            return OutboundRateGuardDecision.Allow();
        }
    }
}

public sealed class NoOpOutboundRateGuard : IOutboundRateGuard
{
    public OutboundRateGuardDecision Evaluate(SendMessageRequest request) => OutboundRateGuardDecision.Allow();
}
