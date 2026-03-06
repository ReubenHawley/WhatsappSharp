namespace WhatsappSharp.McpServer.Domain;

public sealed record SendMessageRequest(string ChatId, string Body);

public sealed record SendMessageResult(string ProviderMessageId, DateTimeOffset SentAtUtc);

public enum AuditAction
{
    SendMessageDenied = 0,
    SendMessageSucceeded = 1
}

public sealed record AuditEntry(
    AuditAction Action,
    string ChatId,
    DateTimeOffset TimestampUtc,
    string Detail);
