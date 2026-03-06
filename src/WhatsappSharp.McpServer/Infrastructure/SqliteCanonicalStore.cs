using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Infrastructure;

public sealed class SqliteCanonicalStore(
    IOptions<CanonicalStoreOptions> options) :
    ICanonicalStoreMigrator,
    IDeviceSessionMetadataRepository,
    IChatRepository,
    IContactRepository,
    IGroupRepository,
    IMessageRepository,
    IMediaItemRepository,
    ISyncCheckpointRepository,
    IAuditTrailRepository,
    ILifecycleEventRepository,
    IProcessedEventRepository
{
    public async ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        var databasePath = ResolveFilePath(options.Value.FilePath);
        var directoryPath = Path.GetDirectoryName(databasePath);

        if (!string.IsNullOrWhiteSpace(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS device_sessions (
                session_id TEXT PRIMARY KEY,
                status INTEGER NOT NULL,
                created_at_utc TEXT NOT NULL,
                restored_at_utc TEXT NULL,
                authenticated_at_utc TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS chats (
                chat_id TEXT PRIMARY KEY,
                display_name TEXT NOT NULL,
                is_group INTEGER NOT NULL,
                last_message_id TEXT NULL,
                last_message_preview TEXT NULL,
                last_message_at_utc TEXT NULL,
                updated_at_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS contacts (
                contact_id TEXT PRIMARY KEY,
                display_name TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS group_chats (
                chat_id TEXT PRIMARY KEY,
                subject TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS group_participants (
                chat_id TEXT NOT NULL,
                contact_id TEXT NOT NULL,
                display_name TEXT NOT NULL,
                updated_at_utc TEXT NOT NULL,
                PRIMARY KEY (chat_id, contact_id)
            );
            CREATE TABLE IF NOT EXISTS messages (
                chat_id TEXT NOT NULL,
                message_id TEXT NOT NULL,
                body TEXT NOT NULL,
                timestamp_utc TEXT NOT NULL,
                is_outbound INTEGER NOT NULL,
                provider_message_id TEXT NULL,
                media_item_id TEXT NULL,
                updated_at_utc TEXT NOT NULL,
                PRIMARY KEY (chat_id, message_id)
            );
            CREATE TABLE IF NOT EXISTS media_items (
                media_item_id TEXT PRIMARY KEY,
                chat_id TEXT NOT NULL,
                message_id TEXT NOT NULL,
                media_type TEXT NOT NULL,
                file_name TEXT NULL,
                content_url TEXT NULL,
                byte_length INTEGER NULL,
                local_path TEXT NULL,
                download_status TEXT NOT NULL,
                created_at_utc TEXT NOT NULL,
                downloaded_at_utc TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS sync_checkpoints (
                scope TEXT PRIMARY KEY,
                cursor TEXT NOT NULL,
                status TEXT NOT NULL,
                item_count INTEGER NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS audit_entries (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                action INTEGER NOT NULL,
                chat_id TEXT NOT NULL,
                timestamp_utc TEXT NOT NULL,
                detail TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS lifecycle_events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                previous_state INTEGER NOT NULL,
                current_state INTEGER NOT NULL,
                occurred_at_utc TEXT NOT NULL,
                reason TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS processed_events (
                event_id TEXT PRIMARY KEY,
                event_type TEXT NOT NULL,
                occurred_at_utc TEXT NOT NULL,
                processed_at_utc TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask UpsertAsync(DeviceSession session, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO device_sessions(session_id, status, created_at_utc, restored_at_utc, authenticated_at_utc)
            VALUES($sessionId, $status, $createdAtUtc, $restoredAtUtc, $authenticatedAtUtc)
            ON CONFLICT(session_id) DO UPDATE SET
                status = excluded.status,
                created_at_utc = excluded.created_at_utc,
                restored_at_utc = excluded.restored_at_utc,
                authenticated_at_utc = excluded.authenticated_at_utc;
            """;
        command.Parameters.AddWithValue("$sessionId", session.SessionId);
        command.Parameters.AddWithValue("$status", (int)session.Status);
        command.Parameters.AddWithValue("$createdAtUtc", session.CreatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$restoredAtUtc", (object?)session.RestoredAtUtc?.ToString("O") ?? DBNull.Value);
        command.Parameters.AddWithValue("$authenticatedAtUtc", (object?)session.AuthenticatedAtUtc?.ToString("O") ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<DeviceSession?> GetSessionMetadataAsync(string sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT session_id, status, created_at_utc, restored_at_utc, authenticated_at_utc
            FROM device_sessions
            WHERE session_id = $sessionId;
            """;
        command.Parameters.AddWithValue("$sessionId", sessionId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new DeviceSession(
            reader.GetString(0),
            string.Empty,
            DateTimeOffset.Parse(reader.GetString(2)),
            reader.IsDBNull(3) ? null : DateTimeOffset.Parse(reader.GetString(3)),
            reader.IsDBNull(4) ? null : DateTimeOffset.Parse(reader.GetString(4)),
            (DeviceSessionStatus)reader.GetInt32(1));
    }

    public async ValueTask DeleteSessionMetadataAsync(string sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM device_sessions WHERE session_id = $sessionId;";
        command.Parameters.AddWithValue("$sessionId", sessionId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask UpsertAsync(ChatRecord chat, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO chats(chat_id, display_name, is_group, last_message_id, last_message_preview, last_message_at_utc, updated_at_utc)
            VALUES($chatId, $displayName, $isGroup, $lastMessageId, $lastMessagePreview, $lastMessageAtUtc, $updatedAtUtc)
            ON CONFLICT(chat_id) DO UPDATE SET
                display_name = excluded.display_name,
                is_group = excluded.is_group,
                last_message_id = excluded.last_message_id,
                last_message_preview = excluded.last_message_preview,
                last_message_at_utc = excluded.last_message_at_utc,
                updated_at_utc = excluded.updated_at_utc;
            """;
        command.Parameters.AddWithValue("$chatId", chat.ChatId);
        command.Parameters.AddWithValue("$displayName", chat.DisplayName);
        command.Parameters.AddWithValue("$isGroup", chat.IsGroup ? 1 : 0);
        command.Parameters.AddWithValue("$lastMessageId", (object?)chat.LastMessageId ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastMessagePreview", (object?)chat.LastMessagePreview ?? DBNull.Value);
        command.Parameters.AddWithValue("$lastMessageAtUtc", (object?)chat.LastMessageAtUtc?.ToString("O") ?? DBNull.Value);
        command.Parameters.AddWithValue("$updatedAtUtc", chat.UpdatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<ChatRecord>> ListChatsAsync(int limit, CancellationToken cancellationToken)
    {
        var chats = new List<ChatRecord>();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT chat_id, display_name, is_group, last_message_id, last_message_preview, last_message_at_utc, updated_at_utc
            FROM chats
            ORDER BY COALESCE(last_message_at_utc, updated_at_utc) DESC, display_name ASC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            chats.Add(MapChat(reader));
        }

        return chats;
    }

    public async ValueTask<ChatRecord?> GetChatAsync(string chatId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT chat_id, display_name, is_group, last_message_id, last_message_preview, last_message_at_utc, updated_at_utc
            FROM chats
            WHERE chat_id = $chatId;
            """;
        command.Parameters.AddWithValue("$chatId", chatId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapChat(reader) : null;
    }

    public async ValueTask UpsertAsync(ContactRecord contact, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO contacts(contact_id, display_name, updated_at_utc)
            VALUES($contactId, $displayName, $updatedAtUtc)
            ON CONFLICT(contact_id) DO UPDATE SET
                display_name = excluded.display_name,
                updated_at_utc = excluded.updated_at_utc;
            """;
        command.Parameters.AddWithValue("$contactId", contact.ContactId);
        command.Parameters.AddWithValue("$displayName", contact.DisplayName);
        command.Parameters.AddWithValue("$updatedAtUtc", contact.UpdatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<ContactRecord>> ListContactsAsync(CancellationToken cancellationToken)
    {
        var contacts = new List<ContactRecord>();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT contact_id, display_name, updated_at_utc FROM contacts ORDER BY display_name ASC;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            contacts.Add(new ContactRecord(reader.GetString(0), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2))));
        }

        return contacts;
    }

    public async ValueTask UpsertGroupChatAsync(GroupChatRecord groupChat, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO group_chats(chat_id, subject, updated_at_utc)
            VALUES($chatId, $subject, $updatedAtUtc)
            ON CONFLICT(chat_id) DO UPDATE SET
                subject = excluded.subject,
                updated_at_utc = excluded.updated_at_utc;
            """;
        command.Parameters.AddWithValue("$chatId", groupChat.ChatId);
        command.Parameters.AddWithValue("$subject", groupChat.Subject);
        command.Parameters.AddWithValue("$updatedAtUtc", groupChat.UpdatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask UpsertParticipantAsync(GroupParticipantRecord participant, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO group_participants(chat_id, contact_id, display_name, updated_at_utc)
            VALUES($chatId, $contactId, $displayName, $updatedAtUtc)
            ON CONFLICT(chat_id, contact_id) DO UPDATE SET
                display_name = excluded.display_name,
                updated_at_utc = excluded.updated_at_utc;
            """;
        command.Parameters.AddWithValue("$chatId", participant.ChatId);
        command.Parameters.AddWithValue("$contactId", participant.ContactId);
        command.Parameters.AddWithValue("$displayName", participant.DisplayName);
        command.Parameters.AddWithValue("$updatedAtUtc", participant.UpdatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask UpsertAsync(MessageRecord message, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO messages(chat_id, message_id, body, timestamp_utc, is_outbound, provider_message_id, media_item_id, updated_at_utc)
                VALUES($chatId, $messageId, $body, $timestampUtc, $isOutbound, $providerMessageId, $mediaItemId, $updatedAtUtc)
                ON CONFLICT(chat_id, message_id) DO UPDATE SET
                    body = excluded.body,
                    timestamp_utc = excluded.timestamp_utc,
                    is_outbound = excluded.is_outbound,
                    provider_message_id = excluded.provider_message_id,
                    media_item_id = excluded.media_item_id,
                    updated_at_utc = excluded.updated_at_utc;
                """;
            command.Parameters.AddWithValue("$chatId", message.ChatId);
            command.Parameters.AddWithValue("$messageId", message.MessageId);
            command.Parameters.AddWithValue("$body", message.Body);
            command.Parameters.AddWithValue("$timestampUtc", message.TimestampUtc.ToString("O"));
            command.Parameters.AddWithValue("$isOutbound", message.IsOutbound ? 1 : 0);
            command.Parameters.AddWithValue("$providerMessageId", (object?)message.ProviderMessageId ?? DBNull.Value);
            command.Parameters.AddWithValue("$mediaItemId", (object?)message.MediaItemId ?? DBNull.Value);
            command.Parameters.AddWithValue("$updatedAtUtc", message.UpdatedAtUtc.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO chats(chat_id, display_name, is_group, last_message_id, last_message_preview, last_message_at_utc, updated_at_utc)
                VALUES($chatId, $displayName, 0, $messageId, $body, $timestampUtc, $updatedAtUtc)
                ON CONFLICT(chat_id) DO UPDATE SET
                    last_message_id = CASE
                        WHEN chats.last_message_at_utc IS NULL OR chats.last_message_at_utc <= excluded.last_message_at_utc
                        THEN excluded.last_message_id
                        ELSE chats.last_message_id
                    END,
                    last_message_preview = CASE
                        WHEN chats.last_message_at_utc IS NULL OR chats.last_message_at_utc <= excluded.last_message_at_utc
                        THEN excluded.last_message_preview
                        ELSE chats.last_message_preview
                    END,
                    last_message_at_utc = CASE
                        WHEN chats.last_message_at_utc IS NULL OR chats.last_message_at_utc <= excluded.last_message_at_utc
                        THEN excluded.last_message_at_utc
                        ELSE chats.last_message_at_utc
                    END,
                    updated_at_utc = excluded.updated_at_utc;
                """;
            command.Parameters.AddWithValue("$chatId", message.ChatId);
            command.Parameters.AddWithValue("$displayName", message.ChatId);
            command.Parameters.AddWithValue("$messageId", message.MessageId);
            command.Parameters.AddWithValue("$body", message.Body);
            command.Parameters.AddWithValue("$timestampUtc", message.TimestampUtc.ToString("O"));
            command.Parameters.AddWithValue("$updatedAtUtc", message.UpdatedAtUtc.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<MessageRecord>> ListMessagesByChatAsync(string chatId, int limit, CancellationToken cancellationToken)
    {
        var messages = new List<MessageRecord>();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT chat_id, message_id, body, timestamp_utc, is_outbound, provider_message_id, media_item_id, updated_at_utc
            FROM messages
            WHERE chat_id = $chatId
            ORDER BY timestamp_utc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$chatId", chatId);
        command.Parameters.AddWithValue("$limit", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            messages.Add(MapMessage(reader));
        }

        return messages;
    }

    public async ValueTask UpsertAsync(MediaItemRecord mediaItem, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO media_items(media_item_id, chat_id, message_id, media_type, file_name, content_url, byte_length, local_path, download_status, created_at_utc, downloaded_at_utc)
            VALUES($mediaItemId, $chatId, $messageId, $mediaType, $fileName, $contentUrl, $byteLength, $localPath, $downloadStatus, $createdAtUtc, $downloadedAtUtc)
            ON CONFLICT(media_item_id) DO UPDATE SET
                chat_id = excluded.chat_id,
                message_id = excluded.message_id,
                media_type = excluded.media_type,
                file_name = excluded.file_name,
                content_url = excluded.content_url,
                byte_length = excluded.byte_length,
                local_path = excluded.local_path,
                download_status = excluded.download_status,
                created_at_utc = excluded.created_at_utc,
                downloaded_at_utc = excluded.downloaded_at_utc;
            """;
        command.Parameters.AddWithValue("$mediaItemId", mediaItem.MediaItemId);
        command.Parameters.AddWithValue("$chatId", mediaItem.ChatId);
        command.Parameters.AddWithValue("$messageId", mediaItem.MessageId);
        command.Parameters.AddWithValue("$mediaType", mediaItem.MediaType);
        command.Parameters.AddWithValue("$fileName", (object?)mediaItem.FileName ?? DBNull.Value);
        command.Parameters.AddWithValue("$contentUrl", (object?)mediaItem.ContentUrl ?? DBNull.Value);
        command.Parameters.AddWithValue("$byteLength", (object?)mediaItem.ByteLength ?? DBNull.Value);
        command.Parameters.AddWithValue("$localPath", (object?)mediaItem.LocalPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$downloadStatus", mediaItem.DownloadStatus);
        command.Parameters.AddWithValue("$createdAtUtc", mediaItem.CreatedAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$downloadedAtUtc", (object?)mediaItem.DownloadedAtUtc?.ToString("O") ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<MediaItemRecord?> GetMediaItemAsync(string mediaItemId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT media_item_id, chat_id, message_id, media_type, file_name, content_url, byte_length, local_path, download_status, created_at_utc, downloaded_at_utc
            FROM media_items
            WHERE media_item_id = $mediaItemId;
            """;
        command.Parameters.AddWithValue("$mediaItemId", mediaItemId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new MediaItemRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetInt64(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.GetString(8),
            DateTimeOffset.Parse(reader.GetString(9)),
            reader.IsDBNull(10) ? null : DateTimeOffset.Parse(reader.GetString(10)));
    }

    public async ValueTask UpsertAsync(SyncCheckpointRecord checkpoint, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO sync_checkpoints(scope, cursor, status, item_count, updated_at_utc)
            VALUES($scope, $cursor, $status, $itemCount, $updatedAtUtc)
            ON CONFLICT(scope) DO UPDATE SET
                cursor = excluded.cursor,
                status = excluded.status,
                item_count = excluded.item_count,
                updated_at_utc = excluded.updated_at_utc;
            """;
        command.Parameters.AddWithValue("$scope", checkpoint.Scope);
        command.Parameters.AddWithValue("$cursor", checkpoint.Cursor);
        command.Parameters.AddWithValue("$status", checkpoint.Status);
        command.Parameters.AddWithValue("$itemCount", checkpoint.ItemCount);
        command.Parameters.AddWithValue("$updatedAtUtc", checkpoint.UpdatedAtUtc.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<SyncCheckpointRecord>> ListCheckpointsAsync(CancellationToken cancellationToken)
    {
        var checkpoints = new List<SyncCheckpointRecord>();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT scope, cursor, status, item_count, updated_at_utc
            FROM sync_checkpoints
            ORDER BY scope ASC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            checkpoints.Add(new SyncCheckpointRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                DateTimeOffset.Parse(reader.GetString(4))));
        }

        return checkpoints;
    }

    public async ValueTask AppendAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO audit_entries(action, chat_id, timestamp_utc, detail)
            VALUES($action, $chatId, $timestampUtc, $detail);
            """;
        command.Parameters.AddWithValue("$action", (int)entry.Action);
        command.Parameters.AddWithValue("$chatId", entry.ChatId);
        command.Parameters.AddWithValue("$timestampUtc", entry.TimestampUtc.ToString("O"));
        command.Parameters.AddWithValue("$detail", entry.Detail);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<AuditEntry>> ListAuditEntriesAsync(CancellationToken cancellationToken)
    {
        var entries = new List<AuditEntry>();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT action, chat_id, timestamp_utc, detail
            FROM audit_entries
            ORDER BY id ASC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(new AuditEntry(
                (AuditAction)reader.GetInt32(0),
                reader.GetString(1),
                DateTimeOffset.Parse(reader.GetString(2)),
                reader.GetString(3)));
        }

        return entries;
    }

    public async ValueTask AppendAsync(LifecycleEventRecord entry, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO lifecycle_events(previous_state, current_state, occurred_at_utc, reason)
            VALUES($previousState, $currentState, $occurredAtUtc, $reason);
            """;
        command.Parameters.AddWithValue("$previousState", (int)entry.PreviousState);
        command.Parameters.AddWithValue("$currentState", (int)entry.CurrentState);
        command.Parameters.AddWithValue("$occurredAtUtc", entry.OccurredAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$reason", entry.Reason);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async ValueTask<IReadOnlyList<LifecycleEventRecord>> ListLifecycleEventsAsync(CancellationToken cancellationToken)
    {
        var entries = new List<LifecycleEventRecord>();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, previous_state, current_state, occurred_at_utc, reason
            FROM lifecycle_events
            ORDER BY id ASC;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            entries.Add(new LifecycleEventRecord(
                reader.GetInt64(0),
                (LifecycleState)reader.GetInt32(1),
                (LifecycleState)reader.GetInt32(2),
                DateTimeOffset.Parse(reader.GetString(3)),
                reader.GetString(4)));
        }

        return entries;
    }

    public async ValueTask<bool> TryRecordAsync(ProcessedEventRecord processedEvent, CancellationToken cancellationToken)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT OR IGNORE INTO processed_events(event_id, event_type, occurred_at_utc, processed_at_utc)
            VALUES($eventId, $eventType, $occurredAtUtc, $processedAtUtc);
            """;
        command.Parameters.AddWithValue("$eventId", processedEvent.EventId);
        command.Parameters.AddWithValue("$eventType", processedEvent.EventType);
        command.Parameters.AddWithValue("$occurredAtUtc", processedEvent.OccurredAtUtc.ToString("O"));
        command.Parameters.AddWithValue("$processedAtUtc", processedEvent.ProcessedAtUtc.ToString("O"));
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private async ValueTask<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = ResolveFilePath(options.Value.FilePath),
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString());
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static ChatRecord MapChat(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2) == 1,
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5)),
            DateTimeOffset.Parse(reader.GetString(6)));

    private static MessageRecord MapMessage(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            DateTimeOffset.Parse(reader.GetString(3)),
            reader.GetInt32(4) == 1,
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            DateTimeOffset.Parse(reader.GetString(7)));

    private static string ResolveFilePath(string configuredPath) =>
        Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));
}

public sealed class SqliteAuditLog(IAuditTrailRepository auditTrailRepository) : IAuditLog
{
    public ValueTask WriteAsync(AuditEntry entry, CancellationToken cancellationToken) =>
        auditTrailRepository.AppendAsync(entry, cancellationToken);
}

public sealed class CompositeSessionRepository(
    FileSessionRepository fileSessionRepository,
    IDeviceSessionMetadataRepository sessionMetadataRepository) : ISessionRepository
{
    public async ValueTask SaveAsync(DeviceSession session, CancellationToken cancellationToken)
    {
        await fileSessionRepository.SaveAsync(session, cancellationToken);
        await sessionMetadataRepository.UpsertAsync(session, cancellationToken);
    }

    public ValueTask<SessionLoadResult> LoadAsync(CancellationToken cancellationToken) =>
        fileSessionRepository.LoadAsync(cancellationToken);

    public async ValueTask DeleteAsync(CancellationToken cancellationToken)
    {
        var current = await fileSessionRepository.LoadAsync(cancellationToken);
        await fileSessionRepository.DeleteAsync(cancellationToken);

        if (current.Session is not null)
        {
            await sessionMetadataRepository.DeleteSessionMetadataAsync(current.Session.SessionId, cancellationToken);
        }
    }
}
