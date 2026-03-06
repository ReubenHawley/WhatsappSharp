using Microsoft.Extensions.Logging;
using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class RealtimeEventIngestionService(
    IWhatsappEventStreamAdapter eventStreamAdapter,
    IProcessedEventRepository processedEventRepository,
    IChatRepository chatRepository,
    IMessageRepository messageRepository,
    ISyncCheckpointRepository syncCheckpointRepository,
    ILifecycleStateStore lifecycleStateStore,
    IWhatsappAuthAdapter authAdapter,
    TimeProvider timeProvider,
    ILogger<RealtimeEventIngestionService> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var @event in eventStreamAdapter.StreamEventsAsync(cancellationToken))
        {
            await ProcessEventAsync(@event, cancellationToken);
        }
    }

    public async ValueTask<bool> ProcessEventAsync(WhatsappEvent @event, CancellationToken cancellationToken)
    {
        var wasRecorded = await processedEventRepository.TryRecordAsync(
            new ProcessedEventRecord(@event.EventId, @event.GetType().Name, @event.OccurredAtUtc, timeProvider.GetUtcNow()),
            cancellationToken);

        if (!wasRecorded)
        {
            logger.LogInformation("Skipping duplicate event {EventId}", @event.EventId);
            return false;
        }

        switch (@event)
        {
            case InboundMessageEvent inbound:
                await messageRepository.UpsertAsync(
                    new MessageRecord(
                        inbound.Message.ChatId,
                        inbound.Message.MessageId,
                        inbound.Message.Body,
                        inbound.Message.TimestampUtc,
                        inbound.Message.IsOutbound,
                        null,
                        inbound.Message.Media?.MediaItemId,
                        timeProvider.GetUtcNow()),
                    cancellationToken);
                await chatRepository.UpsertAsync(
                    new ChatRecord(
                        inbound.Message.ChatId,
                        inbound.Message.ChatId,
                        false,
                        inbound.Message.MessageId,
                        inbound.Message.Body,
                        inbound.Message.TimestampUtc,
                        timeProvider.GetUtcNow()),
                    cancellationToken);
                await syncCheckpointRepository.UpsertAsync(
                    new SyncCheckpointRecord("realtime.inbound", inbound.EventId, "Completed", 1, timeProvider.GetUtcNow()),
                    cancellationToken);
                break;

            case OutboundMessageAcknowledgedEvent outboundAck:
                await syncCheckpointRepository.UpsertAsync(
                    new SyncCheckpointRecord("realtime.outbound-ack", outboundAck.EventId, "Completed", 1, timeProvider.GetUtcNow()),
                    cancellationToken);
                break;

            case ConnectionStateChangedEvent connectionStateChanged:
                await syncCheckpointRepository.UpsertAsync(
                    new SyncCheckpointRecord(
                        "realtime.connection",
                        connectionStateChanged.IsConnected ? "connected" : "disconnected",
                        "Completed",
                        1,
                        timeProvider.GetUtcNow()),
                    cancellationToken);
                break;

            case SessionInvalidatedEvent sessionInvalidated:
                lifecycleStateStore.TransitionTo(LifecycleState.ReauthRequired, timeProvider.GetUtcNow(), sessionInvalidated.Reason);
                await authAdapter.DisconnectAsync(cancellationToken);
                await syncCheckpointRepository.UpsertAsync(
                    new SyncCheckpointRecord("realtime.session", sessionInvalidated.EventId, "Invalidated", 1, timeProvider.GetUtcNow()),
                    cancellationToken);
                break;
        }

        return true;
    }
}
