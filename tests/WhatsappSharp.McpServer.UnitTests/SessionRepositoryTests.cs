using System.Text;
using Microsoft.Extensions.Options;
using WhatsappSharp.McpServer.Application;
using WhatsappSharp.McpServer.Domain;
using WhatsappSharp.McpServer.Infrastructure;

namespace WhatsappSharp.McpServer.UnitTests;

public sealed class SessionRepositoryTests : IDisposable
{
    private readonly string _tempDirectoryPath = Path.Combine(Path.GetTempPath(), "WhatsappSharp.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTripsSessionAndMetadata()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var repository = CreateRepository();
        var session = new DeviceSession(
            "device-1",
            "linked-device-secret",
            DateTimeOffset.Parse("2026-03-06T09:30:00+00:00"),
            DateTimeOffset.Parse("2026-03-06T09:45:00+00:00"),
            DateTimeOffset.Parse("2026-03-06T09:40:00+00:00"),
            DeviceSessionStatus.Restored);

        await repository.SaveAsync(session, CancellationToken.None);
        var loadResult = await repository.LoadAsync(CancellationToken.None);

        Assert.False(loadResult.IsInvalid);
        Assert.NotNull(loadResult.Session);
        Assert.Equal(session, loadResult.Session);
    }

    [Fact]
    public async Task SaveAsync_PersistsEncryptedMaterialInsteadOfPlaintext()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var repository = CreateRepository();
        var session = new DeviceSession(
            "device-2",
            "plain-session-material",
            DateTimeOffset.UtcNow,
            null,
            DateTimeOffset.UtcNow,
            DeviceSessionStatus.Authenticated);

        await repository.SaveAsync(session, CancellationToken.None);

        var persistedJson = await File.ReadAllTextAsync(GetSessionFilePath(), CancellationToken.None);

        Assert.DoesNotContain("plain-session-material", persistedJson, StringComparison.Ordinal);
        Assert.Contains("encryptedSessionMaterial", persistedJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_WhenProtectedPayloadCannotBeDecrypted_ReturnsInvalidResult()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        await File.WriteAllTextAsync(
            GetSessionFilePath(),
            """
            {
              "sessionId": "device-3",
              "encryptedSessionMaterial": "not-valid-base64",
              "createdAtUtc": "2026-03-06T10:00:00+00:00",
              "restoredAtUtc": null,
              "authenticatedAtUtc": "2026-03-06T10:01:00+00:00",
              "status": 1
            }
            """,
            CancellationToken.None);

        var repository = CreateRepository();
        var loadResult = await repository.LoadAsync(CancellationToken.None);

        Assert.True(loadResult.IsInvalid);
        Assert.Null(loadResult.Session);
        Assert.Contains("valid Base-64", loadResult.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DeleteAsync_RemovesStoredSession()
    {
        Directory.CreateDirectory(_tempDirectoryPath);
        var repository = CreateRepository();
        await repository.SaveAsync(
            new DeviceSession("device-4", "secret", DateTimeOffset.UtcNow, null, null, DeviceSessionStatus.PendingPairing),
            CancellationToken.None);

        await repository.DeleteAsync(CancellationToken.None);
        var loadResult = await repository.LoadAsync(CancellationToken.None);

        Assert.False(loadResult.IsInvalid);
        Assert.Null(loadResult.Session);
        Assert.False(File.Exists(GetSessionFilePath()));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectoryPath))
        {
            Directory.Delete(_tempDirectoryPath, recursive: true);
        }
    }

    private FileSessionRepository CreateRepository() =>
        new(
            Options.Create(new SessionStorageOptions { FilePath = GetSessionFilePath() }),
            new FakeSessionSecretProtector());

    private string GetSessionFilePath() => Path.Combine(_tempDirectoryPath, "device-session.json");

    private sealed class FakeSessionSecretProtector : ISessionSecretProtector
    {
        public string Protect(string plaintext) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"wrapped::{plaintext}"));

        public SecretUnprotectResult TryUnprotect(string protectedPayload)
        {
            try
            {
                var plaintext = Encoding.UTF8.GetString(Convert.FromBase64String(protectedPayload));

                if (!plaintext.StartsWith("wrapped::", StringComparison.Ordinal))
                {
                    return SecretUnprotectResult.Failure("Missing envelope prefix.");
                }

                return SecretUnprotectResult.Success(plaintext["wrapped::".Length..]);
            }
            catch (FormatException ex)
            {
                return SecretUnprotectResult.Failure(ex.Message);
            }
        }
    }
}
