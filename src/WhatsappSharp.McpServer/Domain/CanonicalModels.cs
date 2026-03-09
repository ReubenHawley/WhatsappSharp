namespace WhatsappSharp.McpServer.Domain;

public sealed record WhatsappMediaSnapshot(
    string MediaItemId,
    string MediaType,
    string? FileName,
    string? ContentUrl,
    long? ByteLength);

public sealed record ChatRecord(
    string ChatId,
    string DisplayName,
    bool IsGroup,
    string? LastMessageId,
    string? LastMessagePreview,
    DateTimeOffset? LastMessageAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record ContactRecord(
    string ContactId,
    string DisplayName,
    DateTimeOffset UpdatedAtUtc);

public sealed record GroupChatRecord(
    string ChatId,
    string Subject,
    DateTimeOffset UpdatedAtUtc);

public sealed record GroupParticipantRecord(
    string ChatId,
    string ContactId,
    string DisplayName,
    DateTimeOffset UpdatedAtUtc);

public sealed record MessageRecord(
    string ChatId,
    string MessageId,
    string Body,
    DateTimeOffset TimestampUtc,
    bool IsOutbound,
    string? ProviderMessageId,
    string? MediaItemId,
    DateTimeOffset UpdatedAtUtc);

public sealed record MediaItemRecord(
    string MediaItemId,
    string ChatId,
    string MessageId,
    string MediaType,
    string? FileName,
    string? ContentUrl,
    long? ByteLength,
    string? LocalPath,
    string DownloadStatus,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? DownloadedAtUtc);

public sealed record SyncCheckpointRecord(
    string Scope,
    string Cursor,
    string Status,
    int ItemCount,
    DateTimeOffset UpdatedAtUtc);

public sealed record LifecycleEventRecord(
    long Id,
    LifecycleState PreviousState,
    LifecycleState CurrentState,
    DateTimeOffset OccurredAtUtc,
    string Reason);

public sealed record ProcessedEventRecord(
    string EventId,
    string EventType,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset ProcessedAtUtc);

public sealed record InitialSyncResult(
    int ChatCount,
    int ContactCount,
    int GroupParticipantCount,
    int MessageCount,
    int MediaMetadataCount,
    int CheckpointCount,
    DateTimeOffset CompletedAtUtc);

public sealed record SyncStatusSnapshot(
    string State,
    DateTimeOffset? LastUpdatedAtUtc,
    IReadOnlyList<SyncCheckpointRecord> Checkpoints);

public sealed record MediaContentFetchResult(
    byte[] Content,
    string? FileExtension);

public sealed record MediaDownloadResult(
    string MediaItemId,
    string LocalPath,
    bool FromCache,
    long ByteLength);
