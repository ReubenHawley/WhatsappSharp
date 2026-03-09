using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public interface ICanonicalStoreMigrator
{
    ValueTask InitializeAsync(CancellationToken cancellationToken);
}

public interface IDeviceSessionMetadataRepository
{
    ValueTask UpsertAsync(DeviceSession session, CancellationToken cancellationToken);

    ValueTask<DeviceSession?> GetSessionMetadataAsync(string sessionId, CancellationToken cancellationToken);

    ValueTask DeleteSessionMetadataAsync(string sessionId, CancellationToken cancellationToken);
}

public interface IChatRepository
{
    ValueTask UpsertAsync(ChatRecord chat, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<ChatRecord>> ListChatsAsync(int limit, CancellationToken cancellationToken);

    ValueTask<ChatRecord?> GetChatAsync(string chatId, CancellationToken cancellationToken);
}

public interface IContactRepository
{
    ValueTask UpsertAsync(ContactRecord contact, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<ContactRecord>> ListContactsAsync(CancellationToken cancellationToken);
}

public interface IGroupRepository
{
    ValueTask UpsertGroupChatAsync(GroupChatRecord groupChat, CancellationToken cancellationToken);

    ValueTask UpsertParticipantAsync(GroupParticipantRecord participant, CancellationToken cancellationToken);
}

public interface IMessageRepository
{
    ValueTask UpsertAsync(MessageRecord message, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<MessageRecord>> ListMessagesByChatAsync(string chatId, int limit, CancellationToken cancellationToken);
}

public interface IMediaItemRepository
{
    ValueTask UpsertAsync(MediaItemRecord mediaItem, CancellationToken cancellationToken);

    ValueTask<MediaItemRecord?> GetMediaItemAsync(string mediaItemId, CancellationToken cancellationToken);
}

public interface ISyncCheckpointRepository
{
    ValueTask UpsertAsync(SyncCheckpointRecord checkpoint, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<SyncCheckpointRecord>> ListCheckpointsAsync(CancellationToken cancellationToken);
}

public interface IAuditTrailRepository
{
    ValueTask AppendAsync(AuditEntry entry, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<AuditEntry>> ListAuditEntriesAsync(CancellationToken cancellationToken);
}

public interface ILifecycleEventRepository
{
    ValueTask AppendAsync(LifecycleEventRecord entry, CancellationToken cancellationToken);

    ValueTask<IReadOnlyList<LifecycleEventRecord>> ListLifecycleEventsAsync(CancellationToken cancellationToken);
}

public interface IProcessedEventRepository
{
    ValueTask<bool> TryRecordAsync(ProcessedEventRecord processedEvent, CancellationToken cancellationToken);
}

public interface IChatReadService
{
    ValueTask<IReadOnlyList<ChatRecord>> ListChatsAsync(int limit, CancellationToken cancellationToken);
}

public interface IMessageReadService
{
    ValueTask<IReadOnlyList<MessageRecord>> ListMessagesAsync(string chatId, int limit, CancellationToken cancellationToken);
}

public interface ISyncStatusReadService
{
    ValueTask<SyncStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken);
}
