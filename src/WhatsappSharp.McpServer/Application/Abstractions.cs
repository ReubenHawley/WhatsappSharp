using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public interface IWhatsappSessionAdapter
{
    bool IsConnected { get; }

    ValueTask ConnectAsync(CancellationToken cancellationToken);

    ValueTask DisconnectAsync(CancellationToken cancellationToken);

    ValueTask<SendMessageResult> SendTextMessageAsync(SendMessageRequest request, CancellationToken cancellationToken);
}

public interface ISafetyPolicyEvaluator
{
    bool CanSendMessage(SendMessageRequest request);
}

public interface IAuditLog
{
    ValueTask WriteAsync(AuditEntry entry, CancellationToken cancellationToken);
}
