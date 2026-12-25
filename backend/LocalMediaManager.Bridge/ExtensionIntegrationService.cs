using System.Collections.Concurrent;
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

public sealed record ExtensionHandoffCreatedDto(
    string HandoffId,
    int ExpiresInSeconds,
    bool Enabled,
    string TokenMasked,
    string JavBusBaseUrl,
    IReadOnlyList<string> JavBusMirrorUrls);

public sealed record ExtensionHandoffRedeemCommand(string HandoffId);

public sealed record ExtensionHandoffRedeemDto(
    string Token,
    string JavBusBaseUrl,
    IReadOnlyList<string> JavBusMirrorUrls);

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
    private const int HandoffTtlSeconds = 60;

    private sealed record HandoffEntry(
        string Token,
        string JavBusBaseUrl,
        IReadOnlyList<string> JavBusMirrorUrls,
        DateTimeOffset ExpiresAtUtc);

    private readonly ConcurrentDictionary<string, HandoffEntry> handoffs = new(StringComparer.Ordinal);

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

    public async Task<ExtensionHandoffCreatedDto> CreateHandoffAsync(CancellationToken token = default)
    {
        PruneExpiredHandoffs();
        ExtensionTokenResultDto ensured = await EnsureTokenAsync(token);
        string handoffId = GenerateHandoffId();
        handoffs[handoffId] = new(
            ensured.Token,
            ensured.JavBusBaseUrl,
            ensured.JavBusMirrorUrls,
            DateTimeOffset.UtcNow.AddSeconds(HandoffTtlSeconds));
        return new(
            handoffId,
            HandoffTtlSeconds,
            ensured.Enabled,
            ensured.TokenMasked,
            ensured.JavBusBaseUrl,
            ensured.JavBusMirrorUrls);
    }

    public bool HasActiveHandoff(string? handoffId)
    {
        if (string.IsNullOrWhiteSpace(handoffId)) return false;
        string key = handoffId.Trim();
        if (!handoffs.TryGetValue(key, out HandoffEntry? entry)) return false;
        if (entry.ExpiresAtUtc < DateTimeOffset.UtcNow) {
            handoffs.TryRemove(key, out _);
            return false;
        }
        return true;
    }

    public ExtensionHandoffRedeemDto? RedeemHandoff(string? handoffId)
    {
        PruneExpiredHandoffs();
        if (string.IsNullOrWhiteSpace(handoffId)) return null;
        string key = handoffId.Trim();
        if (!handoffs.TryRemove(key, out HandoffEntry? entry)) return null;
        if (entry.ExpiresAtUtc < DateTimeOffset.UtcNow) return null;
        return new(entry.Token, entry.JavBusBaseUrl, entry.JavBusMirrorUrls);
    }

    public static string RenderPairPageHtml(string? handoffId, bool active)
    {
        if (!active || string.IsNullOrWhiteSpace(handoffId)) {
            return """
                <!doctype html>
                <html lang="zh-CN">
                <head>
                  <meta charset="utf-8" />
                  <meta name="viewport" content="width=device-width,initial-scale=1" />
                  <meta name="referrer" content="no-referrer" />
                  <title>LMM浏览器插件 · 配对链接已失效</title>
                  <style>
                    body{margin:0;min-height:100vh;display:grid;place-items:center;padding:24px;background:#0f172a;color:#e2e8f0;font-family:-apple-system,BlinkMacSystemFont,"Segoe UI","Microsoft YaHei UI",sans-serif}
                    main{max-width:440px;width:100%;background:#1e293b;border:1px solid #334155;border-radius:16px;padding:28px;text-align:center;box-shadow:0 20px 50px rgba(0,0,0,.35)}
                    h1{margin:0 0 10px;font-size:19px}
                    p{margin:0;color:#94a3b8;font-size:14px;line-height:1.6}
                  </style>
                </head>
                <body>
                  <main>
                    <h1>一次性配对链接已使用或已过期</h1>
                    <p>为保障安全，桌面端一键配对链接仅 60 秒内单次有效。请回到 Local Media Manager 桌面端重新点击「一键连接浏览器插件」。</p>
                  </main>
                </body>
                </html>
                """;
        }

        string safeIdJson = JsonSerializer.Serialize(handoffId.Trim());
        return """
            <!doctype html>
            <html lang="zh-CN">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width,initial-scale=1" />
              <meta name="referrer" content="no-referrer" />
              <title>正在连接 LMM浏览器插件…</title>
              <style>
                :root{color-scheme:light dark}
                body{margin:0;min-height:100vh;display:grid;place-items:center;padding:24px;background:#f1f5f9;color:#0f172a;font-family:-apple-system,BlinkMacSystemFont,"Segoe UI","Microsoft YaHei UI",sans-serif}
                @media(prefers-color-scheme:dark){body{background:#0f172a;color:#f1f5f9}.card{background:#1e293b;border-color:#334155}.muted{color:#94a3b8}.addr{background:#0f172a;border-color:#334155;color:#cbd5e1}}
                .card{max-width:460px;width:100%;background:#ffffff;border:1px solid #e2e8f0;border-radius:16px;padding:28px;text-align:center;box-shadow:0 16px 40px rgba(15,23,42,.12)}
                .badge{width:54px;height:54px;border-radius:50%;margin:0 auto 14px;display:grid;place-items:center;font-size:26px;font-weight:800;background:rgba(16,185,129,.14);color:#059669}
                .badge.warn{background:rgba(245,158,11,.15);color:#d97706}
                .badge.err{background:rgba(239,68,68,.14);color:#dc2626}
                h1{margin:0 0 8px;font-size:19px}
                .muted{margin:0;color:#64748b;font-size:13.5px;line-height:1.6}
                .addr{margin:14px 0 0;padding:8px 12px;border-radius:8px;background:#f8fafc;border:1px solid #e2e8f0;font-size:12.5px;color:#334155;word-break:break-all}
                .actions{margin-top:18px;display:flex;gap:10px;justify-content:center;flex-wrap:wrap}
                button{border:1px solid transparent;border-radius:9px;padding:8px 16px;font-size:13px;font-weight:700;cursor:pointer}
                .primary{background:#059669;color:#fff}
                .primary:hover{background:#047857}
                .outline{background:transparent;color:inherit;border-color:#94a3b8}
              </style>
            </head>
            <body>
              <main class="card">
                <div id="badge" class="badge">…</div>
                <h1 id="title">正在连接 LMM浏览器插件…</h1>
                <p id="desc" class="muted">请稍候，正在自动同步服务地址、专用 Token 与 JavBus 镜像域名。</p>
                <div id="addr" class="addr"></div>
                <div id="actions" class="actions" hidden></div>
              </main>
              <script>
              (function () {
                var handoffId = __HANDOFF_ID__;
                var basePath = window.location.pathname.replace(/\/api\/extension\/pair-page\/?$/i, '');
                var serverUrl = (window.location.origin + basePath).replace(/\/+$/, '');
                var badgeEl = document.getElementById('badge');
                var titleEl = document.getElementById('title');
                var descEl = document.getElementById('desc');
                var addrEl = document.getElementById('addr');
                var actionsEl = document.getElementById('actions');
                addrEl.textContent = '服务地址：' + serverUrl;

                var redeemed = null;
                var pairedDone = false;
                var pairSent = false;

                function encodePairCode(payload) {
                  var bytes = new TextEncoder().encode(JSON.stringify(payload));
                  var bin = '';
                  for (var i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
                  return 'lmm-pair://' + btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
                }

                function showFallbackCopy(reasonText, isError) {
                  badgeEl.className = 'badge ' + (isError ? 'err' : 'warn');
                  badgeEl.textContent = isError ? '!' : '?';
                  titleEl.textContent = isError ? '自动连接失败' : '未在当前浏览器检测到 LMM浏览器插件';
                  descEl.textContent = reasonText;
                  actionsEl.innerHTML = '';
                  if (redeemed) {
                    var copyBtn = document.createElement('button');
                    copyBtn.className = 'primary';
                    copyBtn.textContent = '复制一键配对码';
                    copyBtn.onclick = function () {
                      var code = encodePairCode({
                        serverUrl: serverUrl,
                        token: redeemed.token,
                        javBusBaseUrl: redeemed.javBusBaseUrl,
                        javBusMirrorUrls: redeemed.javBusMirrorUrls
                      });
                      if (navigator.clipboard && navigator.clipboard.writeText) {
                        navigator.clipboard.writeText(code).then(function () {
                          copyBtn.textContent = '已复制，请粘贴到插件弹窗';
                        }).catch(function () { window.prompt('请复制配对码：', code); });
                      } else {
                        window.prompt('请复制配对码：', code);
                      }
                    };
                    actionsEl.appendChild(copyBtn);
                  }
                  actionsEl.hidden = false;
                }

                function sendPairToExtension() {
                  if (!redeemed || pairedDone) return;
                  pairSent = true;
                  window.postMessage({
                    source: 'lmm-web',
                    type: 'LMM_EXT_PAIR',
                    payload: {
                      serverUrl: serverUrl,
                      token: redeemed.token,
                      javBusBaseUrl: redeemed.javBusBaseUrl,
                      javBusMirrorUrls: redeemed.javBusMirrorUrls
                    }
                  }, window.location.origin);
                }

                window.addEventListener('message', function (event) {
                  if (event.source !== window || event.origin !== window.location.origin) return;
                  var data = event.data;
                  if (!data || data.source !== 'lmm-ext') return;
                  if (data.type === 'LMM_EXT_PONG' && redeemed && !pairedDone) {
                    sendPairToExtension();
                  } else if (data.type === 'LMM_EXT_PAIR_ACK' && !pairedDone) {
                    if (data.ok) {
                      pairedDone = true;
                      badgeEl.className = 'badge';
                      badgeEl.textContent = '✓';
                      titleEl.textContent = '已自动连接 LMM浏览器插件';
                      descEl.textContent = data.message || '服务地址与专用 Token 已同步完成，现在可以关闭此标签页。';
                      actionsEl.innerHTML = '';
                      var closeBtn = document.createElement('button');
                      closeBtn.className = 'outline';
                      closeBtn.textContent = '关闭此页面';
                      closeBtn.onclick = function () { window.close(); };
                      actionsEl.appendChild(closeBtn);
                      actionsEl.hidden = false;
                    } else {
                      pairedDone = true;
                      showFallbackCopy(data.message || '插件配对返回失败，请检查网络或复制配对码手动重试。', true);
                    }
                  }
                });

                fetch(serverUrl + '/api/extension/handoff/redeem', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({ handoffId: handoffId })
                })
                  .then(function (res) {
                    if (!res.ok) throw new Error('配对票据已使用或已过期（HTTP ' + res.status + '），请回桌面端重新点击「一键连接浏览器插件」。');
                    return res.json();
                  })
                  .then(function (data) {
                    redeemed = data;
                    sendPairToExtension();
                    window.postMessage({ source: 'lmm-web', type: 'LMM_EXT_PING' }, window.location.origin);
                    setTimeout(function () { if (!pairedDone) sendPairToExtension(); }, 450);
                    setTimeout(function () { if (!pairedDone) sendPairToExtension(); }, 1100);
                    setTimeout(function () {
                      if (!pairedDone) {
                        showFallbackCopy('请确认已在当前浏览器安装并启用 LMM浏览器插件；若你的主力浏览器不是系统默认浏览器，可点下方「复制一键配对码」到该浏览器插件弹窗粘贴。', false);
                      }
                    }, 3600);
                  })
                  .catch(function (err) {
                    showFallbackCopy(err && err.message ? err.message : '配对票据无效或已过期。', true);
                  });
              })();
              </script>
            </body>
            </html>
            """.Replace("__HANDOFF_ID__", safeIdJson, StringComparison.Ordinal);
    }

    private void PruneExpiredHandoffs()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (var pair in handoffs) {
            if (pair.Value.ExpiresAtUtc < now)
                handoffs.TryRemove(pair.Key, out _);
        }
    }

    private static string GenerateHandoffId()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        string b64 = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return "lmm_ho_" + b64;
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
