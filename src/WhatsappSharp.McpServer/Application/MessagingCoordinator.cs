using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class MessagingCoordinator(
    IWhatsappAuthAdapter authAdapter,
    IWhatsappMessagingAdapter messagingAdapter,
    ISafetyPolicyEvaluator safetyPolicy,
    IAuditLog auditLog)
{
    public async ValueTask<SendMessageResult> SendTextMessageAsync(
        SendMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (!authAdapter.IsConnected)
        {
            await auditLog.WriteAsync(
                new AuditEntry(AuditAction.SendMessageDenied, request.ChatId, DateTimeOffset.UtcNow, "Session disconnected"),
                cancellationToken);

            throw new InvalidOperationException("WhatsApp session is disconnected.");
        }

        var policyDecision = safetyPolicy.Evaluate(request);

        if (!policyDecision.IsAllowed)
        {
            await auditLog.WriteAsync(
                new AuditEntry(AuditAction.SendMessageDenied, request.ChatId, DateTimeOffset.UtcNow, policyDecision.Reason),
                cancellationToken);

            if (policyDecision.RequiresConfirmation)
            {
                throw new InvalidOperationException(policyDecision.Reason);
            }

            throw new UnauthorizedAccessException("Send policy rejected the outbound message.");
        }

        await auditLog.WriteAsync(
            new AuditEntry(AuditAction.SendMessageAllowed, request.ChatId, DateTimeOffset.UtcNow, policyDecision.Reason),
            cancellationToken);

        var result = await messagingAdapter.SendTextMessageAsync(request, cancellationToken);

        await auditLog.WriteAsync(
            new AuditEntry(AuditAction.SendMessageSucceeded, request.ChatId, DateTimeOffset.UtcNow, "Message sent"),
            cancellationToken);

        return result;
    }
}
