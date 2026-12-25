using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ExtensionIntegrationTests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "lmm-ext-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string dataRoot;
    private readonly string dbPath;

    public ExtensionIntegrationTests()
    {
        dataRoot = Path.Combine(tempDir, "dataRoot");
        dbPath = Path.Combine(dataRoot, "data", "LocalMediaManager.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
    }

    private async Task<(ExtensionIntegrationService Ext, MetadataProviderSettingsService ProviderSettings, DeletedMovieHistoryService History)> CreateServicesAsync()
    {
        await DatabaseUpgradeRunner.InitializeFreshAsync(dataRoot);
        var providerSettings = new MetadataProviderSettingsService(dbPath);
        var amaneSync = new AmaneConfigSyncService(dbPath, null, providerSettings);
        var ext = new ExtensionIntegrationService(dbPath, providerSettings, amaneSync);
        var history = new DeletedMovieHistoryService(dbPath);
        return (ext, providerSettings, history);
    }

    private async Task<SqliteConnection> OpenWriteAsync()
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await conn.OpenAsync();
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync();
        return conn;
    }

    [Fact]
    public async Task TokenLifecycle_EnsureResetEnableDisableAndValidation()
    {
        var (ext, _, _) = await CreateServicesAsync();

        ExtensionStatusDto initial = await ext.ReadStatusAsync();
        Assert.True(initial.Enabled);
        Assert.False(initial.HasToken);
        Assert.Equal("", initial.TokenMasked);

        ExtensionTokenResultDto ensured1 = await ext.EnsureTokenAsync();
        Assert.True(ensured1.Enabled);
        Assert.StartsWith("lmm_ext_", ensured1.Token);
        Assert.NotEmpty(ensured1.TokenMasked);
        Assert.True(await ext.ValidateTokenAsync(ensured1.Token));
        Assert.False(await ext.ValidateTokenAsync(ensured1.Token + "x"));
        Assert.False(await ext.ValidateTokenAsync(""));

        // Second Ensure returns the exact same token (idempotent)
        ExtensionTokenResultDto ensured2 = await ext.EnsureTokenAsync();
        Assert.Equal(ensured1.Token, ensured2.Token);

        // Disabling immediately invalidates token checks while preserving stored token
        ExtensionStatusDto disabled = await ext.SetEnabledAsync(false);
        Assert.False(disabled.Enabled);
        Assert.True(disabled.HasToken);
        Assert.False(await ext.ValidateTokenAsync(ensured1.Token));

        // Re-enabling restores validation
        ExtensionStatusDto reEnabled = await ext.SetEnabledAsync(true);
        Assert.True(reEnabled.Enabled);
        Assert.True(await ext.ValidateTokenAsync(ensured1.Token));

        // Reset rotates token and invalidates old token
        ExtensionTokenResultDto reset = await ext.ResetTokenAsync();
        Assert.NotEqual(ensured1.Token, reset.Token);
        Assert.False(await ext.ValidateTokenAsync(ensured1.Token));
        Assert.True(await ext.ValidateTokenAsync(reset.Token));
    }

    [Fact]
    public void SecurityWhitelist_StrictlyRestrictsExtensionPathsAndAllowsExtensionOrigins()
    {
        // Allowed exact minimal-privilege paths
        Assert.True(BridgeRequestSecurity.IsExtensionWhitelistedPath("GET", "/api/extension/ping"));
        Assert.True(BridgeRequestSecurity.IsExtensionWhitelistedPath("POST", "/api/codes/check"));
        Assert.True(BridgeRequestSecurity.IsExtensionWhitelistedPath("POST", "/api/deleted-history"));
        Assert.True(BridgeRequestSecurity.IsExtensionWhitelistedPath("POST", "/api/extension/sync-site-cookie"));

        // Wrong methods on whitelisted paths must be rejected
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("DELETE", "/api/deleted-history"));
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("GET", "/api/deleted-history"));
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("POST", "/api/extension/ping"));

        // Sensitive admin/settings/delete routes must NEVER be accessible via extension token
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("GET", "/api/settings/all"));
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("PUT", "/api/settings/all"));
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("POST", "/api/delete/execute"));
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("GET", "/api/extension/status"));
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("POST", "/api/extension/token/reset"));
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("GET", "/api/libraries"));

        // Browser extension origins are accepted; arbitrary remote origins rejected
        Assert.True(BridgeRequestSecurity.IsAllowedBrowserOrigin("chrome-extension://abcdefghijklmnopabcdefghijklmnop"));
        Assert.True(BridgeRequestSecurity.IsAllowedBrowserOrigin("moz-extension://12345678-1234-1234-1234-123456789abc"));
        Assert.False(BridgeRequestSecurity.IsAllowedBrowserOrigin("https://evil.example.com"));
        Assert.False(BridgeRequestSecurity.IsAllowedBrowserOrigin("chrome-extension://"));
    }

    [Fact]
    public async Task SyncSiteCookie_PersistsJavBusAndOtherSitesAndRejectsInvalidInput()
    {
        var (ext, providerSettings, _) = await CreateServicesAsync();

        ExtensionSyncSiteCookieResultDto javbusRes = await ext.SyncSiteCookieAsync(
            new("javbus", "existmag=mag; PHPSESSID=abc123", SyncToAmane: false));
        Assert.True(javbusRes.Saved);
        Assert.Equal("javbus", javbusRes.SiteKey);
        Assert.Equal("JavBus", javbusRes.SiteLabel);
        Assert.False(javbusRes.SyncedToAmane);

        JavBusSettingsDto javbusSettings = await providerSettings.ReadJavBusAsync();
        Assert.Equal("existmag=mag; PHPSESSID=abc123", javbusSettings.Cookie);
        AmaneSettingsDto amaneSettings = await providerSettings.ReadAmaneAsync();
        Assert.Equal("existmag=mag; PHPSESSID=abc123", amaneSettings.SiteCookies?.JavBus);

        ExtensionSyncSiteCookieResultDto javdbRes = await ext.SyncSiteCookieAsync(
            new("javdb", "_jdb_session=xyz789; over18=1", SyncToAmane: false));
        Assert.True(javdbRes.Saved);
        amaneSettings = await providerSettings.ReadAmaneAsync();
        Assert.Equal("_jdb_session=xyz789; over18=1", amaneSettings.SiteCookies?.JavDb);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            ext.SyncSiteCookieAsync(new("unknown-site", "a=1", SyncToAmane: false)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            ext.SyncSiteCookieAsync(new("javbus", "   ", SyncToAmane: false)));
    }

    [Fact]
    public async Task CheckCodes_ReturnsOwnedEditionFlagsDeletedAndNotOwnedAccurately()
    {
        var (ext, _, history) = await CreateServicesAsync();

        await using (var conn = await OpenWriteAsync()) {
            string now = DateTimeOffset.UtcNow.ToString("O");
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id, Name, LibraryType, IsFolder, IsEnabled, CreatedAt, UpdatedAt)
                VALUES(1, 'StandardLib', 'Standard', 0, 1, $at, $at),
                      (2, 'LocalLib', 'Local', 0, 1, $at, $at),
                      (3, 'FolderLib', 'Local', 1, 1, $at, $at);
                INSERT INTO Movies(Id, Code, Title, CreatedAt, UpdatedAt)
                VALUES(1, 'SSIS-123', 'Owned With Sub And 4K', $at, $at),
                      (2, 'FC2-PPV-987654', 'Owned Uncensored', $at, $at),
                      (3, '', 'Uncoded Local Clip', $at, $at),
                      (4, '', 'Folder Episode', $at, $at);
                INSERT INTO UserMovieState(MovieId, UserRating, HasUserRating, UpdatedAt)
                VALUES(1, 5, 1, $at),
                      (2, 4, 1, $at);
                INSERT INTO MediaFiles(MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, ResolutionWidth, ResolutionHeight, CreatedAt, UpdatedAt)
                VALUES(1, 1, 'C:\TestLib\SSIS-123\SSIS-123-C.mp4', 'c:\testlib\ssis-123\ssis-123-c.mp4', 'SSIS-123-C.mp4', '.mp4', 1000, 'Video', 'Local', 1, 'Present', 3840, 2160, $at, $at),
                      (1, 1, 'C:\TestLib\SSIS-123\SSIS-123.zh.srt', 'c:\testlib\ssis-123\ssis-123.zh.srt', 'SSIS-123.zh.srt', '.srt', 200, 'Subtitle', 'Local', 0, 'Present', NULL, NULL, $at, $at),
                      (2, 1, 'C:\TestLib\FC2-PPV-987654\FC2-PPV-987654.mp4', 'c:\testlib\fc2-ppv-987654\fc2-ppv-987654.mp4', 'FC2-PPV-987654.mp4', '.mp4', 1500, 'Video', 'Local', 1, 'Present', 1920, 1080, $at, $at),
                      (3, 2, 'C:\LocalLib\clip.mp4', 'c:\locallib\clip.mp4', 'clip.mp4', '.mp4', 500, 'Video', 'Local', 1, 'Present', 1920, 1080, $at, $at),
                      (4, 3, 'C:\FolderLib\ep1.mp4', 'c:\folderlib\ep1.mp4', 'ep1.mp4', '.mp4', 800, 'Video', 'Local', 1, 'Present', 1920, 1080, $at, $at);
                INSERT INTO Tags(Name, NormalizedName, Source, CreatedAt, UpdatedAt)
                VALUES('无码破解', '无码破解', 'User', $at, $at);
                INSERT INTO MovieTags(MovieId, TagId, CreatedAt)
                VALUES(2, last_insert_rowid(), $at);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            await cmd.ExecuteNonQueryAsync();
        }

        await history.AddManualAsync(new("ABP-999", "Deleted Title", "Actor A", 2, "不合口味"));

        CodeCheckResponseDto res = await history.CheckCodesAsync(["ssis-123", "FC2-PPV-987654", "ABP-999", "IPX-404"]);
        Assert.Equal(4, res.Items.Count);
        Assert.Equal(2, res.OwnedCount);
        Assert.Equal(1, res.DeletedCount);
        Assert.Equal(1, res.NotOwnedCount);

        CodeCheckItemDto owned1 = res.Items[0];
        Assert.Equal("owned", owned1.Status);
        Assert.Equal(5, owned1.Rating);
        Assert.True(owned1.HasSubtitle);
        Assert.True(owned1.Is4k);
        Assert.False(owned1.IsUncensored);

        CodeCheckItemDto owned2 = res.Items[1];
        Assert.Equal("owned", owned2.Status);
        Assert.Equal(4, owned2.Rating);
        Assert.False(owned2.HasSubtitle);
        Assert.False(owned2.Is4k);
        Assert.True(owned2.IsUncensored);

        CodeCheckItemDto deleted = res.Items[2];
        Assert.Equal("deleted", deleted.Status);
        Assert.Equal(2, deleted.LastRating);
        Assert.Equal("不合口味", deleted.Reason);

        CodeCheckItemDto notOwned = res.Items[3];
        Assert.Equal("not_owned", notOwned.Status);

        ExtensionPingDto ping = await ext.ReadPingAsync("3.7.1", "");
        Assert.True(ping.Ok);
        // Must count only Standard-library active present movies (2), excluding Local/Folder libraries (2).
        Assert.Equal(2, ping.MovieCount);
        Assert.Equal(1, ping.DeletedCount);
        Assert.Equal("", ping.DevTag);

        // Verify MediaCardDto projects FileSizeBytes for single videos (used on uncoded landscape cards).
        MediaPageDto page = await ProductReader.ReadVideosPageAsync(dbPath, "http://127.0.0.1:47831", "", "imported_desc", 10, 0);
        MediaCardDto? uncodedCard = page.Items.FirstOrDefault(item => item.DataId == 3);
        Assert.NotNull(uncodedCard);
        Assert.Equal(500, uncodedCard!.FileSizeBytes);
    }

    [Fact]
    public async Task Handoff_SingleUseCreatesRedeemsOnceAndRejectsReplayOrUnknown()
    {
        var (ext, _, _) = await CreateServicesAsync();

        // Handoff creation must NOT be exposed to extension tokens
        Assert.False(BridgeRequestSecurity.IsExtensionWhitelistedPath("POST", "/api/extension/handoff"));

        ExtensionHandoffCreatedDto created = await ext.CreateHandoffAsync();
        Assert.StartsWith("lmm_ho_", created.HandoffId);
        Assert.Equal(60, created.ExpiresInSeconds);
        Assert.True(ext.HasActiveHandoff(created.HandoffId));

        string activeHtml = ExtensionIntegrationService.RenderPairPageHtml(created.HandoffId, true);
        Assert.Contains("/api/extension/handoff/redeem", activeHtml);
        Assert.Contains("LMM浏览器插件", activeHtml);

        // First redeem succeeds and returns valid token
        ExtensionHandoffRedeemDto? redeemed = ext.RedeemHandoff(created.HandoffId);
        Assert.NotNull(redeemed);
        Assert.StartsWith("lmm_ext_", redeemed!.Token);
        Assert.True(await ext.ValidateTokenAsync(redeemed.Token));

        // Second redeem (replay) is strictly rejected
        Assert.False(ext.HasActiveHandoff(created.HandoffId));
        Assert.Null(ext.RedeemHandoff(created.HandoffId));
        Assert.Null(ext.RedeemHandoff("lmm_ho_unknown"));
    }
}
