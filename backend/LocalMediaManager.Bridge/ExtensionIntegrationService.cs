using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record ExtensionStatusDto(
    bool Enabled,
    bool HasToken,
    string TokenMasked,
    string JavBusBaseUrl,
    IReadOnlyList<string> JavBusMirrorUrls);

public sealed record ExtensionTokenResultDto(
    bool Enabled,
    string Token,
    string TokenMasked,
    string JavBusBaseUrl,
    IReadOnlyList<string> JavBusMirrorUrls);

public sealed record ExtensionToggleCommand(bool Enabled);

public sealed record ExtensionPingDto(
    bool Ok,
    string Product,
    string Version,
    string DevTag,
    long MovieCount,
    long DeletedCount,
    string JavBusBaseUrl,
    IReadOnlyList<string> JavBusMirrorUrls,
    bool AmaneConfigured);

public sealed record ExtensionSyncSiteCookieCommand(
    string SiteKey,
    string Cookie,
    bool SyncToAmane = true);

public sealed record ExtensionSyncSiteCookieResultDto(
    bool Saved,
    string SiteKey,
    string SiteLabel,
    int CookieLength,
    bool SyncedToAmane,
    string Message);

/// <summary>
/// Manages dedicated minimal-privilege credentials and endpoints for the LMM
/// browser extension (bidirectional pairing, read-only code status checks,
/// deleted-code ledger additions, and 1-click site Cookie sync).
/// </summary>
public sealed class ExtensionIntegrationService(
    string databasePath,
    MetadataProviderSettingsService providerSettings,
    AmaneConfigSyncService amaneConfigSync)
{
    public const string ExtensionTokenHeader = "X-LMM-Extension-Token";
    private const string KeyEnabled = "extension.enabled";
    private const string KeyApiToken = "extension.apiToken";

    private static readonly Dictionary<string, (string AppSettingsKey, string Label)> SupportedCookieSites =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["javbus"] = ("metadata.amane.cookie.javbus", "JavBus"),
            ["javdb"] = ("metadata.amane.cookie.javdb", "JavDB"),
            ["javlibrary"] = ("metadata.amane.cookie.javlibrary", "JavLibrary"),
            ["dmm"] = ("metadata.amane.cookie.dmm", "DMM / FANZA"),
            ["fc2"] = ("metadata.amane.cookie.fc2", "FC2"),
        };

    public async Task<ExtensionStatusDto> ReadStatusAsync(CancellationToken token = default)
    {
        (bool enabled, string apiToken) = await ReadCredentialsAsync(token);
        JavBusSettingsDto javbus = await ReadJavBusSafeAsync();
        return new(
            enabled,
            !string.IsNullOrWhiteSpace(apiToken),
            MaskToken(apiToken),
            javbus.BaseUrl,
            javbus.MirrorUrls ?? []);
    }

    public async Task<ExtensionTokenResultDto> EnsureTokenAsync(CancellationToken token = default)
    {
        (bool enabled, string apiToken) = await ReadCredentialsAsync(token);
        bool changed = false;
        if (string.IsNullOrWhiteSpace(apiToken)) {
            apiToken = GenerateToken();
            changed = true;
        }
        if (!enabled) {
            enabled = true;
            changed = true;
        }
        if (changed)
            await WriteCredentialsAsync(enabled, apiToken, token);
        JavBusSettingsDto javbus = await ReadJavBusSafeAsync();
        return new(
            enabled,
            apiToken,
            MaskToken(apiToken),
            javbus.BaseUrl,
            javbus.MirrorUrls ?? []);
    }

    public async Task<ExtensionTokenResultDto> ResetTokenAsync(CancellationToken token = default)
    {
        (bool enabled, _) = await ReadCredentialsAsync(token);
        string apiToken = GenerateToken();
        await WriteCredentialsAsync(enabled, apiToken, token);
        JavBusSettingsDto javbus = await ReadJavBusSafeAsync();
        return new(
            enabled,
            apiToken,
            MaskToken(apiToken),
            javbus.BaseUrl,
            javbus.MirrorUrls ?? []);
    }

    public async Task<ExtensionStatusDto> SetEnabledAsync(bool enabled, CancellationToken token = default)
    {
        (_, string apiToken) = await ReadCredentialsAsync(token);
        await WriteCredentialsAsync(enabled, apiToken, token);
        JavBusSettingsDto javbus = await ReadJavBusSafeAsync();
        return new(
            enabled,
            !string.IsNullOrWhiteSpace(apiToken),
            MaskToken(apiToken),
            javbus.BaseUrl,
            javbus.MirrorUrls ?? []);
    }

    public async Task<bool> ValidateTokenAsync(string? supplied, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(supplied)) return false;
        (bool enabled, string stored) = await ReadCredentialsAsync(token);
        if (!enabled || string.IsNullOrWhiteSpace(stored)) return false;
        byte[] left = Encoding.UTF8.GetBytes(supplied.Trim());
        byte[] right = Encoding.UTF8.GetBytes(stored.Trim());
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    public async Task<ExtensionPingDto> ReadPingAsync(string version, string devTag, CancellationToken token = default)
    {
        long movieCount = 0;
        long deletedCount = 0;
        if (File.Exists(databasePath)) {
            await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadOnly, token);
            bool hasFolderColumn = await SqlitePriority.ColumnExistsAsync(conn, "Libraries", "IsFolder", token);
            const string activeAcrossAllEnabledLibraries =
                "EXISTS(SELECT 1 FROM MediaFiles hf LEFT JOIN Libraries hfl ON hfl.Id=hf.LibraryId WHERE hf.MovieId=m.Id AND hf.MediaType='Video' AND COALESCE(hf.ExistsState,'')<>'Missing' AND (hf.LibraryId IS NULL OR COALESCE(hfl.IsEnabled,1)=1))";
            string standardScope = MetadataHealthDefinition.StandardMovie("m", hasFolderColumn);
            movieCount = await ScalarCountAsync(
                conn,
                $"SELECT COUNT(*) FROM Movies m WHERE {activeAcrossAllEnabledLibraries} AND {standardScope}",
                token);
            if (await SqlitePriority.TableExistsAsync(conn, "DeletedMovieHistory", token))
                deletedCount = await ScalarCountAsync(conn, "SELECT COUNT(*) FROM DeletedMovieHistory", token);
        }
        JavBusSettingsDto javbus = await ReadJavBusSafeAsync();
        bool amaneConfigured = false;
        try {
            AmaneSettingsDto amane = await providerSettings.ReadAmaneAsync();
            amaneConfigured = amane.Enabled && !string.IsNullOrWhiteSpace(amane.BaseUrl);
        } catch { /* best effort */ }
        return new(
            true,
            "Local Media Manager",
            version,
            devTag,
            movieCount,
            deletedCount,
            javbus.BaseUrl,
            javbus.MirrorUrls ?? [],
            amaneConfigured);
    }

    public async Task<ExtensionSyncSiteCookieResultDto> SyncSiteCookieAsync(
        ExtensionSyncSiteCookieCommand? command,
        CancellationToken token = default)
    {
        string rawKey = (command?.SiteKey ?? "").Trim().ToLowerInvariant();
        if (!SupportedCookieSites.TryGetValue(rawKey, out (string AppSettingsKey, string Label) site))
            throw new ArgumentException($"不支持的站点标识：{rawKey}（支持 javbus / javdb / javlibrary / dmm / fc2）。");

        string cookie = (command?.Cookie ?? "").Trim();
        if (string.IsNullOrWhiteSpace(cookie))
            throw new ArgumentException($"未读取到 {site.Label} 的有效 Cookie，请先在浏览器中登录或刷新页面后再同步。");
        if (cookie.Length > 32_768)
            throw new ArgumentException("Cookie 内容异常过长，已拒绝保存。");

        await RunWriteAsync(async (connection, transaction, ct) => {
            await StoreSettingAsync(connection, transaction, site.AppSettingsKey, cookie, "secret", ct);
            if (rawKey == "javbus")
                await StoreSettingAsync(connection, transaction, "metadata.javbus.cookie", cookie, "secret", ct);
        }, token);
        providerSettings.InvalidateCache();

        bool syncedToAmane = false;
        string extra = "";
        if (command?.SyncToAmane != false) {
            try {
                AmaneSettingsDto amane = await providerSettings.ReadAmaneAsync();
                if (amane.Enabled && !string.IsNullOrWhiteSpace(amane.BaseUrl) && !string.IsNullOrWhiteSpace(amane.ApiToken)) {
                    ProviderNetworkSettingsDto network = await providerSettings.ReadNetworkAsync();
                    AmaneCookieSyncResult syncResult = await amaneConfigSync.SyncSiteCookiesAsync(amane, network, [rawKey], token);
                    syncedToAmane = syncResult.Attempted && syncResult.Succeeded;
                    if (!syncedToAmane && !string.IsNullOrWhiteSpace(syncResult.Message))
                        extra = $"（已保存到 LMM；同步至 Amane 提示：{syncResult.Message}）";
                }
            } catch (Exception ex) {
                extra = $"（已保存到 LMM；Amane 暂不可达：{ex.Message}）";
            }
        }

        string msg = syncedToAmane
            ? $"已将 {site.Label} Cookie 同步保存到 LMM 并下发至 Amane。"
            : $"已将 {site.Label} Cookie 保存到 LMM 站点 Cookie 设置{extra}";
        return new(true, rawKey, site.Label, cookie.Length, syncedToAmane, msg);
    }

    private async Task<JavBusSettingsDto> ReadJavBusSafeAsync()
    {
        try { return await providerSettings.ReadJavBusAsync(); }
        catch { return SettingsDefaults.JavBus; }
    }

    private async Task<(bool Enabled, string ApiToken)> ReadCredentialsAsync(CancellationToken token)
    {
        if (!File.Exists(databasePath)) return (true, "");
        await using SqliteConnection conn = await OpenAsync(SqliteOpenMode.ReadOnly, token);
        if (!await SqlitePriority.TableExistsAsync(conn, "AppSettings", token)) return (true, "");
        await using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Key, ValueJson FROM AppSettings WHERE Key IN ($k1, $k2)";
        cmd.Parameters.AddWithValueSafe("$k1", KeyEnabled);
        cmd.Parameters.AddWithValueSafe("$k2", KeyApiToken);
        bool enabled = true;
        string apiToken = "";
        await using SqliteDataReader reader = await cmd.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) {
            string key = reader.GetString(0);
            string raw = reader.IsDBNull(1) ? "" : reader.GetString(1);
            if (key == KeyEnabled) {
                try { enabled = JsonSerializer.Deserialize<bool>(raw); } catch { enabled = true; }
            } else if (key == KeyApiToken) {
                try { apiToken = JsonSerializer.Deserialize<string>(raw) ?? ""; } catch { apiToken = ""; }
            }
        }
        return (enabled, apiToken.Trim());
    }

    private async Task WriteCredentialsAsync(bool enabled, string apiToken, CancellationToken token)
    {
        await RunWriteAsync(async (connection, transaction, ct) => {
            await StoreSettingAsync(connection, transaction, KeyEnabled, enabled, "boolean", ct);
            await StoreSettingAsync(connection, transaction, KeyApiToken, apiToken, "secret", ct);
        }, token);
    }

    private async Task RunWriteAsync(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task> action,
        CancellationToken token)
    {
        await using SqliteConnection connection = await OpenAsync(SqliteOpenMode.ReadWrite, token);
        await using SqliteTransaction transaction = (SqliteTransaction)await connection.BeginTransactionAsync(token);
        await action(connection, transaction, token);
        await transaction.CommitAsync(token);
    }

    private static async Task StoreSettingAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string key,
        object value,
        string valueType,
        CancellationToken token)
    {
        await using SqliteCommand cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO AppSettings(Key, ValueJson, ValueType, UpdatedAt)
            VALUES($key, $val, $type, $now)
            ON CONFLICT(Key) DO UPDATE SET
                ValueJson = excluded.ValueJson,
                ValueType = excluded.ValueType,
                UpdatedAt = excluded.UpdatedAt
            """;
        cmd.Parameters.AddWithValueSafe("$key", key);
        cmd.Parameters.AddWithValueSafe("$val", JsonSerializer.Serialize(value));
        cmd.Parameters.AddWithValueSafe("$type", valueType);
        cmd.Parameters.AddWithValueSafe("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(token);
    }

    private async Task<SqliteConnection> OpenAsync(SqliteOpenMode mode, CancellationToken token)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath,
            Mode = mode,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
            DefaultTimeout = 5,
        }.ToString());
        await conn.OpenAsync(token);
        await SqlitePriority.ConfigureConnectionAsync(conn, mode, token);
        return conn;
    }

    private static async Task<long> ScalarCountAsync(SqliteConnection conn, string sql, CancellationToken token)
    {
        await using SqliteCommand cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        object? raw = await cmd.ExecuteScalarAsync(token);
        return raw is null or DBNull ? 0 : Convert.ToInt64(raw);
    }

    private static string GenerateToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        string b64 = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return "lmm_ext_" + b64;
    }

    internal static string MaskToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return "";
        string t = token.Trim();
        if (t.Length <= 12) return "••••••••";
        return $"{t[..10]}••••••{t[^4..]}";
    }
}
