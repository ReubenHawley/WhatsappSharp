namespace WhatsappSharp.McpServer.Domain;

public sealed record SendMessageRequest(string ChatId, string Body, bool Confirmed = false);

public sealed record SendMessageResult(string ProviderMessageId, DateTimeOffset SentAtUtc);

public sealed record PairingCodePayload(
    string Payload,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record LinkedDeviceSession(
    string SessionId,
    string SessionMaterial,
    DateTimeOffset AuthenticatedAtUtc);

public sealed record WhatsappChatSnapshot(
    string ChatId,
    string DisplayName,
    bool IsGroup,
    DateTimeOffset? LastMessageAtUtc);

public sealed record WhatsappContactSnapshot(
    string ContactId,
    string DisplayName);

public sealed record WhatsappGroupParticipantSnapshot(
    string ChatId,
    string ContactId,
    string DisplayName);

public sealed record WhatsappMessageSnapshot(
    string ChatId,
    string MessageId,
    string Body,
    DateTimeOffset TimestampUtc,
    bool IsOutbound,
    WhatsappMediaSnapshot? Media = null);

public enum DeviceSessionStatus
{
    PendingPairing = 0,
    Authenticated = 1,
    Restored = 2,
    Invalid = 3
}

public sealed record DeviceSession(
    string SessionId,
    string SessionMaterial,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? RestoredAtUtc,
    DateTimeOffset? AuthenticatedAtUtc,
    DeviceSessionStatus Status);

public sealed record SecretUnprotectResult(
    bool Succeeded,
    string? Plaintext,
    string? FailureReason)
{
    public static SecretUnprotectResult Success(string plaintext) => new(true, plaintext, null);

    public static SecretUnprotectResult Failure(string reason) => new(false, null, reason);
}

public sealed record SessionLoadResult(
    DeviceSession? Session,
    bool IsInvalid,
    string? FailureReason)
{
    public static SessionLoadResult NotFound() => new(null, false, null);

    public static SessionLoadResult Found(DeviceSession session) => new(session, false, null);

    public static SessionLoadResult Invalid(string reason) => new(null, true, reason);
}

public abstract record WhatsappEvent(
    string EventId,
    DateTimeOffset OccurredAtUtc);

public sealed record InboundMessageEvent(
    string EventId,
    DateTimeOffset OccurredAtUtc,
    WhatsappMessageSnapshot Message) : WhatsappEvent(EventId, OccurredAtUtc);

public sealed record OutboundMessageAcknowledgedEvent(
    string EventId,
    DateTimeOffset OccurredAtUtc,
    string ChatId,
    string ProviderMessageId) : WhatsappEvent(EventId, OccurredAtUtc);

public sealed record ConnectionStateChangedEvent(
    string EventId,
    DateTimeOffset OccurredAtUtc,
    bool IsConnected) : WhatsappEvent(EventId, OccurredAtUtc);

public sealed record SessionInvalidatedEvent(
    string EventId,
    DateTimeOffset OccurredAtUtc,
    string Reason) : WhatsappEvent(EventId, OccurredAtUtc);

public enum AuditAction
{
    SendMessageDenied = 0,
    SendMessageAllowed = 1,
    SendMessageSucceeded = 2
}

public sealed record AuditEntry(
    AuditAction Action,
    string ChatId,
    DateTimeOffset TimestampUtc,
    string Detail);

public sealed record OutboundRateGuardDecision(
    bool IsAllowed,
    string Reason)
{
    public static OutboundRateGuardDecision Allow() => new(true, "Allowed by rate guard.");

    public static OutboundRateGuardDecision Deny(string reason) => new(false, reason);
}

public sealed record OutboundPolicyDecision(
    bool IsAllowed,
    bool RequiresConfirmation,
    string Reason)
{
    public static OutboundPolicyDecision Allow() => new(true, false, "Allowed by outbound policy.");

    public static OutboundPolicyDecision Deny(string reason) => new(false, false, reason);

    public static OutboundPolicyDecision RequireConfirmation(string reason) => new(false, true, reason);
}
