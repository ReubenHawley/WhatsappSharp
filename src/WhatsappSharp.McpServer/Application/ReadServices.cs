using WhatsappSharp.McpServer.Domain;

namespace WhatsappSharp.McpServer.Application;

public sealed class ChatReadService(IChatRepository chatRepository) : IChatReadService
{
    public ValueTask<IReadOnlyList<ChatRecord>> ListChatsAsync(int limit, CancellationToken cancellationToken) =>
        chatRepository.ListChatsAsync(limit, cancellationToken);
}

public sealed class MessageReadService(IMessageRepository messageRepository) : IMessageReadService
{
    public ValueTask<IReadOnlyList<MessageRecord>> ListMessagesAsync(string chatId, int limit, CancellationToken cancellationToken) =>
        messageRepository.ListMessagesByChatAsync(chatId, limit, cancellationToken);
}

public sealed class SyncStatusReadService(ISyncCheckpointRepository syncCheckpointRepository) : ISyncStatusReadService
{
    public async ValueTask<SyncStatusSnapshot> GetStatusAsync(CancellationToken cancellationToken)
    {
        var checkpoints = await syncCheckpointRepository.ListCheckpointsAsync(cancellationToken);
        var overall = checkpoints.FirstOrDefault(checkpoint => checkpoint.Scope == "initial.overall");

        return new SyncStatusSnapshot(
            overall?.Status ?? "NotStarted",
            checkpoints.OrderByDescending(checkpoint => checkpoint.UpdatedAtUtc).Select(checkpoint => checkpoint.UpdatedAtUtc).FirstOrDefault(),
            checkpoints);
    }
}
