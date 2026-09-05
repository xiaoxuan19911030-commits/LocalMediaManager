using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class RemoteDeviceAuthServiceTests
{
    [Fact]
    public async Task PairApproveCompleteRefreshReuseAndRevokeAreEnforced()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-remote-auth-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string database = Path.Combine(root, "LocalMediaManager.db");
        try
        {
            await CreateSchemaAsync(database);
            var service = new RemoteDeviceAuthService(database);
            var request = await service.CreatePairingRequestAsync("Windows test", CancellationToken.None);
            await Assert.ThrowsAsync<RemoteAuthException>(() => service.CompletePairingAsync(request.PairingId, request.DeviceCode, CancellationToken.None));
            await service.ApprovePairingAsync(request.PairingId, true, CancellationToken.None);
            RemoteTokenResponse first = await service.CompletePairingAsync(request.PairingId, request.DeviceCode, CancellationToken.None);
            Assert.NotEmpty(first.AccessToken);
            Assert.NotEmpty(first.RefreshToken);
            Assert.NotNull(await service.ValidateAccessTokenAsync(first.AccessToken, CancellationToken.None));

            RemoteTokenResponse rotated = await service.RefreshAsync(first.RefreshToken, CancellationToken.None);
            Assert.NotEqual(first.RefreshToken, rotated.RefreshToken);
            await using (var inspect = new SqliteConnection($"Data Source={database};Mode=ReadOnly"))
            {
                await inspect.OpenAsync();
                await using var check = inspect.CreateCommand();
                check.CommandText = "SELECT COUNT(*) FROM RemoteRefreshTokens WHERE TokenHash=$raw";
                check.Parameters.AddWithValue("$raw", first.RefreshToken);
                Assert.Equal(0L, (long)(await check.ExecuteScalarAsync())!);
            }
            await Assert.ThrowsAsync<RemoteAuthException>(() => service.RefreshAsync(first.RefreshToken, CancellationToken.None));
            Assert.Null(await service.ValidateAccessTokenAsync(first.AccessToken, CancellationToken.None));
            Assert.Null(await service.ValidateAccessTokenAsync(rotated.AccessToken, CancellationToken.None));

            await service.RevokeDeviceAsync(first.DeviceId, CancellationToken.None);
            Assert.Null(await service.ValidateAccessTokenAsync(rotated.AccessToken, CancellationToken.None));
            await Assert.ThrowsAsync<RemoteAuthException>(() => service.RefreshAsync(rotated.RefreshToken, CancellationToken.None));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task PendingAndRejectedPairingsDoNotIssueCredentials()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-remote-auth-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string database = Path.Combine(root, "LocalMediaManager.db");
        try
        {
            await CreateSchemaAsync(database);
            var service = new RemoteDeviceAuthService(database);
            var pending = await service.CreatePairingRequestAsync("pending", CancellationToken.None);
            Assert.Single(await service.GetPendingPairingsAsync(CancellationToken.None));
            await service.ApprovePairingAsync(pending.PairingId, false, CancellationToken.None);
            await Assert.ThrowsAsync<RemoteAuthException>(() => service.CompletePairingAsync(pending.PairingId, pending.DeviceCode, CancellationToken.None));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ExpiredPairingsHideConfirmationCodeInManagementHistory()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-remote-auth-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string database = Path.Combine(root, "LocalMediaManager.db");
        try
        {
            await CreateSchemaAsync(database);
            var service = new RemoteDeviceAuthService(database);
            var request = await service.CreatePairingRequestAsync("expired", CancellationToken.None);
            await using (var connection = new SqliteConnection($"Data Source={database}"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE RemotePairingRequests SET ExpiresAt=$expires WHERE PairingId=$id";
                command.Parameters.AddWithValue("$expires", DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"));
                command.Parameters.AddWithValue("$id", request.PairingId);
                await command.ExecuteNonQueryAsync();
            }
            var history = await service.GetPairingHistoryAsync(10, CancellationToken.None);
            var item = Assert.Single(history);
            Assert.Equal("Expired", item.Status);
            Assert.Null(item.ConfirmationCode);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static async Task CreateSchemaAsync(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        string migrations = Path.Combine(AppContext.BaseDirectory, "migrations");
        string sql = await File.ReadAllTextAsync(Path.Combine(migrations, "0021_RemoteDeviceAuth.sql"));
        sql += await File.ReadAllTextAsync(Path.Combine(migrations, "0022_RemotePairingManagement.sql"));
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE DatabaseMetadata(Key TEXT PRIMARY KEY, Value TEXT NOT NULL);" + sql;
        await command.ExecuteNonQueryAsync();
    }
}
