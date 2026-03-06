using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class MessagingCoordinator(
    IWhatsappSessionAdapter sessionAdapter,
    ISafetyPolicyEvaluator safetyPolicy,
    IAuditLog auditLog)
{
    public async ValueTask<SendMessageResult> SendTextMessageAsync(
        SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (!sessionAdapter.IsConnected)
        {
            await auditLog.WriteAsync(
                new AuditEntry(AuditAction.SendMessageDenied, request.ChatId, DateTimeOffset.UtcNow, "Session disconnected"),
                cancellationToken);

            throw new InvalidOperationException("WhatsApp session is disconnected.");
        }

        if (!safetyPolicy.CanSendMessage(request))
        {
            await auditLog.WriteAsync(
                new AuditEntry(AuditAction.SendMessageDenied, request.ChatId, DateTimeOffset.UtcNow, "Policy denied outbound send"),
                cancellationToken);

            throw new UnauthorizedAccessException("Send policy rejected the outbound message.");
        }

        var result = await sessionAdapter.SendTextMessageAsync(request, cancellationToken);

        await auditLog.WriteAsync(
            new AuditEntry(AuditAction.SendMessageSucceeded, request.ChatId, DateTimeOffset.UtcNow, "Message sent"),
            cancellationToken);

        return result;
    }
}
