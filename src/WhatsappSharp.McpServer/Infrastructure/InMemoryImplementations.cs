using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Infrastructure;

public sealed class InMemoryWhatsappSessionAdapter : IWhatsappSessionAdapter
{
    private int _sequence;

    public bool IsConnected { get; private set; }

    public List<SendMessageRequest> OutboundMessages { get; } = new();

    public ValueTask ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = true;
        return ValueTask.CompletedTask;
    }

    public ValueTask DisconnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = false;
        return ValueTask.CompletedTask;
    }

    public ValueTask<SendMessageResult> SendTextMessageAsync(SendMessageRequest request, CancellationToken cancellationToken)
    {
        if (!IsConnected)
        {
            throw new InvalidOperationException("Adapter must be connected before sending messages.");
        }

        OutboundMessages.Add(request);
        _sequence++;

        return ValueTask.FromResult(new SendMessageResult($"provider-{_sequence}", DateTimeOffset.UtcNow));
    }
}

public sealed class StaticContactSafetyPolicy(IEnumerable<string> blockedChatIds) : ISafetyPolicyEvaluator
{
    private readonly HashSet<string> _blockedChatIds = new(blockedChatIds, StringComparer.Ordinal);

    public bool CanSendMessage(SendMessageRequest request) => !_blockedChatIds.Contains(request.ChatId);
}

public sealed class InMemoryAuditLog : IAuditLog
{
    public List<AuditEntry> Entries { get; } = new();

    public ValueTask WriteAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        Entries.Add(entry);
        return ValueTask.CompletedTask;
    }
}

public sealed class AllowAllPolicy : ISafetyPolicyEvaluator
{
    public bool CanSendMessage(SendMessageRequest request) => true;
}

public sealed class BlocklistPolicy(IEnumerable<string> blockedChatIds) : ISafetyPolicyEvaluator
{
    private readonly HashSet<string> _blockedChatIds = new(blockedChatIds, StringComparer.Ordinal);

    public bool CanSendMessage(SendMessageRequest request) => !_blockedChatIds.Contains(request.ChatId);
}
