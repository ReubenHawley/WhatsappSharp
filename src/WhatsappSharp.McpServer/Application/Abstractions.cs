using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public interface IWhatsappAuthAdapter
{
    bool IsConnected { get; }

    ValueTask ConnectAsync(CancellationToken cancellationToken);

    ValueTask DisconnectAsync(CancellationToken cancellationToken);

    ValueTask<bool> HasPersistedSessionAsync(CancellationToken cancellationToken);

    ValueTask<PairingCodePayload> RequestPairingCodeAsync(CancellationToken cancellationToken);

    ValueTask<LinkedDeviceSession> WaitForPairingLinkAsync(CancellationToken cancellationToken);
}

public interface IWhatsappMessagingAdapter
{
    ValueTask<SendMessageResult> SendTextMessageAsync(SendMessageRequest request, CancellationToken cancellationToken);
}

public interface IWhatsappSyncAdapter
{
    IAsyncEnumerable<WhatsappChatSnapshot> GetChatsAsync(CancellationToken cancellationToken);

    IAsyncEnumerable<WhatsappContactSnapshot> GetContactsAsync(CancellationToken cancellationToken);

    IAsyncEnumerable<WhatsappGroupParticipantSnapshot> GetGroupParticipantsAsync(string chatId, CancellationToken cancellationToken);

    IAsyncEnumerable<WhatsappMessageSnapshot> GetMessagesAsync(string chatId, int limit, CancellationToken cancellationToken);
}

public interface IWhatsappEventStreamAdapter
{
    IAsyncEnumerable<WhatsappEvent> StreamEventsAsync(CancellationToken cancellationToken);
}

public interface ISessionRepository
{
    ValueTask SaveAsync(DeviceSession session, CancellationToken cancellationToken);

    ValueTask<SessionLoadResult> LoadAsync(CancellationToken cancellationToken);

    ValueTask DeleteAsync(CancellationToken cancellationToken);
}

public interface ISessionSecretProtector
{
    string Protect(string plaintext);

    SecretUnprotectResult TryUnprotect(string protectedPayload);
}

public interface IPairingQrPresentationStore
{
    PairingCodePayload? Current { get; }

    ValueTask PresentAsync(PairingCodePayload payload, CancellationToken cancellationToken);

    ValueTask ClearAsync(CancellationToken cancellationToken);
}

public interface IOutboundRateGuard
{
    OutboundRateGuardDecision Evaluate(SendMessageRequest request);
}

public interface IMediaContentFetcher
{
    ValueTask<MediaContentFetchResult> FetchAsync(MediaItemRecord mediaItem, CancellationToken cancellationToken);
}

public interface ISafetyPolicyEvaluator
{
    OutboundPolicyDecision Evaluate(SendMessageRequest request);
}

public interface IAuditLog
{
    ValueTask WriteAsync(AuditEntry entry, CancellationToken cancellationToken);
}
