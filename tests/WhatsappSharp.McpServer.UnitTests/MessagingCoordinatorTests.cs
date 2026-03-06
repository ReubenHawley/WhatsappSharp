using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.UnitTests;

public sealed class MessagingCoordinatorTests
{
    [Fact]
    public async Task SendTextMessageAsync_WhenSessionDisconnected_ThrowsAndAuditsFailure()
    {
        var adapter = new FakeAdapter(isConnected: false);
        var policy = new AllowAllPolicy();
        var audit = new InMemoryAuditLog();
        var sut = new MessagingCoordinator(adapter, policy, audit);

        var request = new SendMessageRequest("12345@wa", "Hello");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SendTextMessageAsync(request, CancellationToken.None).AsTask());

        Assert.Equal("WhatsApp session is disconnected.", ex.Message);
        Assert.Single(audit.Entries);
        Assert.Equal(AuditAction.SendMessageDenied, audit.Entries[0].Action);
    }

    [Fact]
    public async Task SendTextMessageAsync_WhenPolicyRejects_DoesNotSendAndAuditsFailure()
    {
        var adapter = new FakeAdapter(isConnected: true);
        var policy = new BlocklistPolicy(new[] { "12345@wa" });
        var audit = new InMemoryAuditLog();
        var sut = new MessagingCoordinator(adapter, policy, audit);

        var request = new SendMessageRequest("12345@wa", "Hello");

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sut.SendTextMessageAsync(request, CancellationToken.None).AsTask());

        Assert.Equal("Send policy rejected the outbound message.", ex.Message);
        Assert.Empty(adapter.SentMessages);
        Assert.Single(audit.Entries);
        Assert.Equal(AuditAction.SendMessageDenied, audit.Entries[0].Action);
    }

    [Fact]
    public async Task SendTextMessageAsync_WhenAllowed_SendsAndAuditsSuccess()
    {
        var adapter = new FakeAdapter(isConnected: true);
        var policy = new AllowAllPolicy();
        var audit = new InMemoryAuditLog();
        var sut = new MessagingCoordinator(adapter, policy, audit);

        var request = new SendMessageRequest("67890@wa", "Status update");

        var result = await sut.SendTextMessageAsync(request, CancellationToken.None);

        Assert.Equal("msg-1", result.ProviderMessageId);
        Assert.Single(adapter.SentMessages);
        Assert.Single(audit.Entries);
        Assert.Equal(AuditAction.SendMessageSucceeded, audit.Entries[0].Action);
    }

    private sealed class FakeAdapter(bool isConnected) : IWhatsappSessionAdapter
    {
        private int _counter;

        public bool IsConnected { get; private set; } = isConnected;

        public List<SendMessageRequest> SentMessages { get; } = new();

        public ValueTask ConnectAsync(CancellationToken cancellationToken) => new();

        public ValueTask DisconnectAsync(CancellationToken cancellationToken)
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }

        public ValueTask<SendMessageResult> SendTextMessageAsync(SendMessageRequest request, CancellationToken cancellationToken)
        {
            SentMessages.Add(request);
            _counter++;
            return ValueTask.FromResult(new SendMessageResult($"msg-{_counter}", DateTimeOffset.UtcNow));
        }
    }
}
