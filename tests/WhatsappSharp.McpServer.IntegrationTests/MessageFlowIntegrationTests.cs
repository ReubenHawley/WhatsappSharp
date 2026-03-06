using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.IntegrationTests;

public sealed class MessageFlowIntegrationTests
{
    [Fact]
    public async Task EndToEnd_MessageSend_PersistsAuditTrail()
    {
        var adapter = new InMemoryWhatsappSessionAdapter();
        var policy = new StaticContactSafetyPolicy(Array.Empty<string>());
        var audit = new InMemoryAuditLog();
        var coordinator = new MessagingCoordinator(adapter, policy, audit);

        await adapter.ConnectAsync(CancellationToken.None);

        var request = new SendMessageRequest("alice@wa", "Ping");
        var result = await coordinator.SendTextMessageAsync(request, CancellationToken.None);

        Assert.Equal("provider-1", result.ProviderMessageId);
        Assert.Single(adapter.OutboundMessages);
        Assert.Equal("Ping", adapter.OutboundMessages[0].Body);
        Assert.Collection(
            audit.Entries,
            entry => Assert.Equal(AuditAction.SendMessageSucceeded, entry.Action));
    }
}
