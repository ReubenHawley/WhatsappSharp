using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class InitialSyncCoordinator(
    IWhatsappAuthAdapter authAdapter,
    IWhatsappSyncAdapter syncAdapter,
    IChatRepository chatRepository,
    IContactRepository contactRepository,
    IGroupRepository groupRepository,
    IMessageRepository messageRepository,
    IMediaItemRepository mediaItemRepository,
    ISyncCheckpointRepository syncCheckpointRepository,
    ILifecycleStateStore lifecycleStateStore,
    TimeProvider timeProvider,
    IOptions<InitialSyncOptions> options,
    ILogger<InitialSyncCoordinator> logger)
{
    public async ValueTask<InitialSyncResult> RunAsync(CancellationToken cancellationToken)
    {
        if (lifecycleStateStore.CurrentState == LifecycleState.RestoringSession)
        {
            lifecycleStateStore.TransitionTo(
                LifecycleState.SyncingInitialData,
                timeProvider.GetUtcNow(),
                "Restored session requires an initial sync pass.");
        }
        else if (lifecycleStateStore.CurrentState != LifecycleState.SyncingInitialData)
        {
            throw new InvalidOperationException(
                $"Initial sync requires lifecycle state {LifecycleState.SyncingInitialData} or {LifecycleState.RestoringSession}, but current state is {lifecycleStateStore.CurrentState}.");
        }

        if (!authAdapter.IsConnected)
        {
            await authAdapter.ConnectAsync(cancellationToken);
        }

        var chatCount = 0;
        var contactCount = 0;
        var participantCount = 0;
        var messageCount = 0;
        var mediaCount = 0;
        var checkpointCount = 0;

        var chats = new List<WhatsappChatSnapshot>();
        await foreach (var chat in syncAdapter.GetChatsAsync(cancellationToken))
        {
            chats.Add(chat);
            await chatRepository.UpsertAsync(
                new ChatRecord(
                    chat.ChatId,
                    chat.DisplayName,
                    chat.IsGroup,
                    null,
                    null,
                    chat.LastMessageAtUtc,
                    timeProvider.GetUtcNow()),
                cancellationToken);

            if (chat.IsGroup)
            {
                await groupRepository.UpsertGroupChatAsync(
                    new GroupChatRecord(chat.ChatId, chat.DisplayName, timeProvider.GetUtcNow()),
                    cancellationToken);
            }

            chatCount++;
        }

        await syncCheckpointRepository.UpsertAsync(
            new SyncCheckpointRecord("initial.chats", $"count:{chatCount}", "Completed", chatCount, timeProvider.GetUtcNow()),
            cancellationToken);
        checkpointCount++;

        await foreach (var contact in syncAdapter.GetContactsAsync(cancellationToken))
        {
            await contactRepository.UpsertAsync(
                new ContactRecord(contact.ContactId, contact.DisplayName, timeProvider.GetUtcNow()),
                cancellationToken);
            contactCount++;
        }

        await syncCheckpointRepository.UpsertAsync(
            new SyncCheckpointRecord("initial.contacts", $"count:{contactCount}", "Completed", contactCount, timeProvider.GetUtcNow()),
            cancellationToken);
        checkpointCount++;

        foreach (var chat in chats.Where(chat => chat.IsGroup))
        {
            await foreach (var participant in syncAdapter.GetGroupParticipantsAsync(chat.ChatId, cancellationToken))
            {
                await groupRepository.UpsertParticipantAsync(
                    new GroupParticipantRecord(
                        participant.ChatId,
                        participant.ContactId,
                        participant.DisplayName,
                        timeProvider.GetUtcNow()),
                    cancellationToken);
                participantCount++;
            }
        }

        await syncCheckpointRepository.UpsertAsync(
            new SyncCheckpointRecord("initial.group-participants", $"count:{participantCount}", "Completed", participantCount, timeProvider.GetUtcNow()),
            cancellationToken);
        checkpointCount++;

        foreach (var chat in chats)
        {
            await foreach (var message in syncAdapter.GetMessagesAsync(chat.ChatId, options.Value.MessagesPerChatLimit, cancellationToken))
            {
                await messageRepository.UpsertAsync(
                    new MessageRecord(
                        message.ChatId,
                        message.MessageId,
                        message.Body,
                        message.TimestampUtc,
                        message.IsOutbound,
                        null,
                        message.Media?.MediaItemId,
                        timeProvider.GetUtcNow()),
                    cancellationToken);
                messageCount++;

                if (message.Media is not null)
                {
                    await mediaItemRepository.UpsertAsync(
                        new MediaItemRecord(
                            message.Media.MediaItemId,
                            message.ChatId,
                            message.MessageId,
                            message.Media.MediaType,
                            message.Media.FileName,
                            message.Media.ContentUrl,
                            message.Media.ByteLength,
                            null,
                            "MetadataOnly",
                            timeProvider.GetUtcNow(),
                            null),
                        cancellationToken);
                    mediaCount++;
                }
            }
        }

        await syncCheckpointRepository.UpsertAsync(
            new SyncCheckpointRecord("initial.messages", $"count:{messageCount}", "Completed", messageCount, timeProvider.GetUtcNow()),
            cancellationToken);
        checkpointCount++;

        var completedAtUtc = timeProvider.GetUtcNow();
        await syncCheckpointRepository.UpsertAsync(
            new SyncCheckpointRecord("initial.overall", "complete", "Completed", messageCount, completedAtUtc),
            cancellationToken);
        checkpointCount++;

        lifecycleStateStore.TransitionTo(LifecycleState.Ready, completedAtUtc, "Initial sync completed successfully.");

        logger.LogInformation(
            "Initial sync completed. Chats={ChatCount} Contacts={ContactCount} Participants={ParticipantCount} Messages={MessageCount} Media={MediaCount}",
            chatCount,
            contactCount,
            participantCount,
            messageCount,
            mediaCount);

        return new InitialSyncResult(
            chatCount,
            contactCount,
            participantCount,
            messageCount,
            mediaCount,
            checkpointCount,
            completedAtUtc);
    }
}
