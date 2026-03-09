using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace WhatsappSharp.McpServer.Infrastructure;

public sealed class InMemoryWhatsappAuthAdapter(
    ISessionRepository sessionRepository,
    TimeProvider timeProvider) : IWhatsappAuthAdapter
{
    private int _pairingSequence;
    private TaskCompletionSource<LinkedDeviceSession> _pairingLinkCompletionSource = CreatePairingLinkCompletionSource();

    public bool IsConnected { get; private set; }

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

    public async ValueTask<bool> HasPersistedSessionAsync(CancellationToken cancellationToken)
    {
        var loadResult = await sessionRepository.LoadAsync(cancellationToken);
        return loadResult.Session is not null && !loadResult.IsInvalid;
    }

    public ValueTask<PairingCodePayload> RequestPairingCodeAsync(CancellationToken cancellationToken)
    {
        var issuedAtUtc = timeProvider.GetUtcNow();
        _pairingSequence++;

        return ValueTask.FromResult(
            new PairingCodePayload(
                $"pairing-{_pairingSequence}",
                issuedAtUtc,
                issuedAtUtc.AddMinutes(1)));
    }

    public async ValueTask<LinkedDeviceSession> WaitForPairingLinkAsync(CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(() => _pairingLinkCompletionSource.TrySetCanceled(cancellationToken));
        var linkedDeviceSession = await _pairingLinkCompletionSource.Task.WaitAsync(cancellationToken);
        _pairingLinkCompletionSource = CreatePairingLinkCompletionSource();
        return linkedDeviceSession;
    }

    public void CompletePairing(LinkedDeviceSession linkedDeviceSession) =>
        _pairingLinkCompletionSource.TrySetResult(linkedDeviceSession);

    private static TaskCompletionSource<LinkedDeviceSession> CreatePairingLinkCompletionSource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class InMemoryWhatsappMessagingAdapter(IWhatsappAuthAdapter authAdapter) : IWhatsappMessagingAdapter
{
    private int _sequence;

    public List<SendMessageRequest> OutboundMessages { get; } = new();

    public ValueTask<SendMessageResult> SendTextMessageAsync(SendMessageRequest request, CancellationToken cancellationToken)
    {
        if (!authAdapter.IsConnected)
        {
            throw new InvalidOperationException("Adapter must be connected before sending messages.");
        }

        OutboundMessages.Add(request);
        _sequence++;

        return ValueTask.FromResult(new SendMessageResult($"provider-{_sequence}", DateTimeOffset.UtcNow));
    }
}

public sealed class InMemoryWhatsappSyncAdapter : IWhatsappSyncAdapter
{
    public List<WhatsappChatSnapshot> Chats { get; } = new();

    public List<WhatsappContactSnapshot> Contacts { get; } = new();

    public List<WhatsappGroupParticipantSnapshot> GroupParticipants { get; } = new();

    public List<WhatsappMessageSnapshot> Messages { get; } = new();

    public async IAsyncEnumerable<WhatsappChatSnapshot> GetChatsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var chat in Chats)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return chat;
            await Task.Yield();
        }
    }

    public async IAsyncEnumerable<WhatsappContactSnapshot> GetContactsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var contact in Contacts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return contact;
            await Task.Yield();
        }
    }

    public async IAsyncEnumerable<WhatsappGroupParticipantSnapshot> GetGroupParticipantsAsync(
        string chatId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var participant in GroupParticipants.Where(participant => string.Equals(participant.ChatId, chatId, StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return participant;
            await Task.Yield();
        }
    }

    public async IAsyncEnumerable<WhatsappMessageSnapshot> GetMessagesAsync(
        string chatId,
        int limit,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var message in Messages
                     .Where(message => string.Equals(message.ChatId, chatId, StringComparison.Ordinal))
                     .Take(limit))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return message;
            await Task.Yield();
        }
    }
}

public sealed class InMemoryWhatsappEventStreamAdapter : IWhatsappEventStreamAdapter
{
    private readonly Channel<WhatsappEvent> _eventChannel = Channel.CreateUnbounded<WhatsappEvent>();

    public void Publish(WhatsappEvent @event)
    {
        _eventChannel.Writer.TryWrite(@event);
    }

    public async IAsyncEnumerable<WhatsappEvent> StreamEventsAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (await _eventChannel.Reader.WaitToReadAsync(cancellationToken))
        {
            while (_eventChannel.Reader.TryRead(out var @event))
            {
                yield return @event;
            }
        }
    }
}

public sealed class InMemoryLifecycleStateStore : ILifecycleStateStore
{
    private readonly Lock _lock = new();
    private readonly List<LifecycleTransition> _transitions = new();
    private LifecycleState _currentState = LifecycleState.Uninitialized;

    public LifecycleState CurrentState
    {
        get
        {
            lock (_lock)
            {
                return _currentState;
            }
        }
    }

    public IReadOnlyList<LifecycleTransition> Transitions
    {
        get
        {
            lock (_lock)
            {
                return _transitions.ToArray();
            }
        }
    }

    public LifecycleTransition TransitionTo(LifecycleState nextState, DateTimeOffset transitionedAtUtc, string reason)
    {
        lock (_lock)
        {
            var transition = new LifecycleTransition(_currentState, nextState, transitionedAtUtc, reason);
            _currentState = nextState;
            _transitions.Add(transition);
            return transition;
        }
    }
}

public sealed class InMemoryLifecycleEventRepository : ILifecycleEventRepository
{
    public List<LifecycleEventRecord> Entries { get; } = new();

    public ValueTask AppendAsync(LifecycleEventRecord entry, CancellationToken cancellationToken)
    {
        Entries.Add(entry with { Id = Entries.Count + 1 });
        return ValueTask.CompletedTask;
    }

    public ValueTask<IReadOnlyList<LifecycleEventRecord>> ListLifecycleEventsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<LifecycleEventRecord>>(Entries.ToArray());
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

public sealed class StaticContactSafetyPolicy(IEnumerable<string> blockedChatIds) : ISafetyPolicyEvaluator
{
    private readonly HashSet<string> _blockedChatIds = new(blockedChatIds, StringComparer.Ordinal);

    public OutboundPolicyDecision Evaluate(SendMessageRequest request) =>
        _blockedChatIds.Contains(request.ChatId)
            ? OutboundPolicyDecision.Deny("Chat is blocked by static contact policy.")
            : OutboundPolicyDecision.Allow();
}

public sealed class AllowAllPolicy : ISafetyPolicyEvaluator
{
    public OutboundPolicyDecision Evaluate(SendMessageRequest request) => OutboundPolicyDecision.Allow();
}

public sealed class BlocklistPolicy(IEnumerable<string> blockedChatIds) : ISafetyPolicyEvaluator
{
    private readonly HashSet<string> _blockedChatIds = new(blockedChatIds, StringComparer.Ordinal);

    public OutboundPolicyDecision Evaluate(SendMessageRequest request) =>
        _blockedChatIds.Contains(request.ChatId)
            ? OutboundPolicyDecision.Deny("Chat is blocked by blocklist policy.")
            : OutboundPolicyDecision.Allow();
}

public sealed class FilePairingQrPresentationStore(IOptions<PairingPresentationOptions> options) : IPairingQrPresentationStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public PairingCodePayload? Current { get; private set; }

    public async ValueTask PresentAsync(PairingCodePayload payload, CancellationToken cancellationToken)
    {
        Current = payload;

        var filePath = ResolveFilePath(options.Value.FilePath);
        var directoryPath = Path.GetDirectoryName(filePath);

        if (!string.IsNullOrWhiteSpace(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        var json = JsonSerializer.Serialize(payload, SerializerOptions);
        await File.WriteAllTextAsync(filePath, json, cancellationToken);
    }

    public ValueTask ClearAsync(CancellationToken cancellationToken)
    {
        Current = null;

        var filePath = ResolveFilePath(options.Value.FilePath);

        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        return ValueTask.CompletedTask;
    }

    private static string ResolveFilePath(string configuredPath) =>
        Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));
}

public sealed class FileSessionRepository(
    IOptions<SessionStorageOptions> options,
    ISessionSecretProtector sessionSecretProtector) : ISessionRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public async ValueTask SaveAsync(DeviceSession session, CancellationToken cancellationToken)
    {
        var filePath = ResolveFilePath(options.Value.FilePath);
        var directoryPath = Path.GetDirectoryName(filePath);

        if (!string.IsNullOrWhiteSpace(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        var document = new StoredDeviceSessionDocument(
            session.SessionId,
            sessionSecretProtector.Protect(session.SessionMaterial),
            session.CreatedAtUtc,
            session.RestoredAtUtc,
            session.AuthenticatedAtUtc,
            session.Status);

        var json = JsonSerializer.Serialize(document, SerializerOptions);
        await File.WriteAllTextAsync(filePath, json, cancellationToken);
    }

    public async ValueTask<SessionLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        var filePath = ResolveFilePath(options.Value.FilePath);

        if (!File.Exists(filePath))
        {
            return SessionLoadResult.NotFound();
        }

        StoredDeviceSessionDocument? document;

        try
        {
            var json = await File.ReadAllTextAsync(filePath, cancellationToken);
            document = JsonSerializer.Deserialize<StoredDeviceSessionDocument>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            return SessionLoadResult.Invalid($"Stored session file is invalid JSON: {ex.Message}");
        }

        if (document is null)
        {
            return SessionLoadResult.Invalid("Stored session file did not contain a session document.");
        }

        var unprotectResult = sessionSecretProtector.TryUnprotect(document.EncryptedSessionMaterial);

        if (!unprotectResult.Succeeded || string.IsNullOrWhiteSpace(unprotectResult.Plaintext))
        {
            return SessionLoadResult.Invalid(unprotectResult.FailureReason ?? "Stored session material could not be decrypted.");
        }

        return SessionLoadResult.Found(
            new DeviceSession(
                document.SessionId,
                unprotectResult.Plaintext,
                document.CreatedAtUtc,
                document.RestoredAtUtc,
                document.AuthenticatedAtUtc,
                document.Status));
    }

    public ValueTask DeleteAsync(CancellationToken cancellationToken)
    {
        var filePath = ResolveFilePath(options.Value.FilePath);

        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }

        return ValueTask.CompletedTask;
    }

    private static string ResolveFilePath(string configuredPath) =>
        Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));

    private sealed record StoredDeviceSessionDocument(
        string SessionId,
        string EncryptedSessionMaterial,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset? RestoredAtUtc,
        DateTimeOffset? AuthenticatedAtUtc,
        DeviceSessionStatus Status);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsDataProtectionSessionSecretProtector : ISessionSecretProtector
{
    public string Protect(string plaintext)
    {
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var protectedBytes = ProtectedData.Protect(plaintextBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public SecretUnprotectResult TryUnprotect(string protectedPayload)
    {
        try
        {
            var protectedBytes = Convert.FromBase64String(protectedPayload);
            var plaintextBytes = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            return SecretUnprotectResult.Success(Encoding.UTF8.GetString(plaintextBytes));
        }
        catch (FormatException ex)
        {
            return SecretUnprotectResult.Failure($"Stored session payload is not valid base64: {ex.Message}");
        }
        catch (CryptographicException ex)
        {
            return SecretUnprotectResult.Failure($"Stored session payload could not be decrypted: {ex.Message}");
        }
    }
}
