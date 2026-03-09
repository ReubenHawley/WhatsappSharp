using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.UnitTests;

public sealed class MessagingCoordinatorTests
{
    [Fact]
    public async Task SendTextMessageAsync_WhenSessionDisconnected_ThrowsAndAuditsFailure()
    {
        var authAdapter = new FakeAuthAdapter(isConnected: false);
        var messagingAdapter = new FakeMessagingAdapter();
        var policy = new AllowAllPolicy();
        var audit = new InMemoryAuditLog();
        var sut = new MessagingCoordinator(authAdapter, messagingAdapter, policy, audit);

        var request = new SendMessageRequest("12345@wa", "Hello");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SendTextMessageAsync(request, CancellationToken.None).AsTask());

        Assert.Equal("WhatsApp session is disconnected.", ex.Message);
        Assert.Single(audit.Entries);
        Assert.Equal(AuditAction.SendMessageDenied, audit.Entries[0].Action);
    }

    [Fact]
    public async Task SendTextMessageAsync_WhenPolicyRejects_DoesNotSendAndAuditsFailure()
    {
        var authAdapter = new FakeAuthAdapter(isConnected: true);
        var messagingAdapter = new FakeMessagingAdapter();
        var policy = new BlocklistPolicy(new[] { "12345@wa" });
        var audit = new InMemoryAuditLog();
        var sut = new MessagingCoordinator(authAdapter, messagingAdapter, policy, audit);

        var request = new SendMessageRequest("12345@wa", "Hello");

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sut.SendTextMessageAsync(request, CancellationToken.None).AsTask());

        Assert.Equal("Send policy rejected the outbound message.", ex.Message);
        Assert.Empty(messagingAdapter.SentMessages);
        Assert.Single(audit.Entries);
        Assert.Equal(AuditAction.SendMessageDenied, audit.Entries[0].Action);
    }

    [Fact]
    public async Task SendTextMessageAsync_WhenAllowed_SendsAndAuditsSuccess()
    {
        var authAdapter = new FakeAuthAdapter(isConnected: true);
        var messagingAdapter = new FakeMessagingAdapter();
        var policy = new AllowAllPolicy();
        var audit = new InMemoryAuditLog();
        var sut = new MessagingCoordinator(authAdapter, messagingAdapter, policy, audit);

        var request = new SendMessageRequest("67890@wa", "Status update");

        var result = await sut.SendTextMessageAsync(request, CancellationToken.None);

        Assert.Equal("msg-1", result.ProviderMessageId);
        Assert.Single(messagingAdapter.SentMessages);
        Assert.Collection(
            audit.Entries,
            entry => Assert.Equal(AuditAction.SendMessageAllowed, entry.Action),
            entry => Assert.Equal(AuditAction.SendMessageSucceeded, entry.Action));
    }

    private sealed class FakeAuthAdapter(bool isConnected) : IWhatsappAuthAdapter
    {
        public bool IsConnected { get; private set; } = isConnected;

        public ValueTask ConnectAsync(CancellationToken cancellationToken) => new();

        public ValueTask DisconnectAsync(CancellationToken cancellationToken)
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> HasPersistedSessionAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(false);

        public ValueTask<PairingCodePayload> RequestPairingCodeAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult(new PairingCodePayload("pairing", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(1)));

        public ValueTask<LinkedDeviceSession> WaitForPairingLinkAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeMessagingAdapter : IWhatsappMessagingAdapter
    {
        private int _counter;

        public List<SendMessageRequest> SentMessages { get; } = new();

        public ValueTask<SendMessageResult> SendTextMessageAsync(SendMessageRequest request, CancellationToken cancellationToken)
        {
            SentMessages.Add(request);
            _counter++;
            return ValueTask.FromResult(new SendMessageResult($"msg-{_counter}", DateTimeOffset.UtcNow));
        }
    }
}
