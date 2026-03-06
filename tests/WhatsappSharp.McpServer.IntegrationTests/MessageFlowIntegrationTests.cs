using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.IntegrationTests;

public sealed class MessageFlowIntegrationTests
{
    [Fact]
    public async Task EndToEnd_MessageSend_PersistsAuditTrail()
    {
        var authAdapter = new InMemoryWhatsappAuthAdapter(new StubSessionRepository(), TimeProvider.System);
        var messagingAdapter = new InMemoryWhatsappMessagingAdapter(authAdapter);
        var policy = new StaticContactSafetyPolicy(Array.Empty<string>());
        var audit = new InMemoryAuditLog();
        var coordinator = new MessagingCoordinator(authAdapter, messagingAdapter, policy, audit);

        await authAdapter.ConnectAsync(CancellationToken.None);

        var request = new SendMessageRequest("alice@wa", "Ping");
        var result = await coordinator.SendTextMessageAsync(request, CancellationToken.None);

        Assert.Equal("provider-1", result.ProviderMessageId);
        Assert.Single(messagingAdapter.OutboundMessages);
        Assert.Equal("Ping", messagingAdapter.OutboundMessages[0].Body);
        Assert.Collection(
            audit.Entries,
            entry => Assert.Equal(AuditAction.SendMessageAllowed, entry.Action),
            entry => Assert.Equal(AuditAction.SendMessageSucceeded, entry.Action));
    }

    private sealed class StubSessionRepository : ISessionRepository
    {
        public ValueTask SaveAsync(DeviceSession session, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public ValueTask<SessionLoadResult> LoadAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(SessionLoadResult.NotFound());

        public ValueTask DeleteAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
