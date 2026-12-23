using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

/// <summary>
/// Centralized exception-to-Chinese formatter for user-facing API responses,
/// task logs, and health diagnostics. Preserves existing Chinese business messages
/// while translating raw English runtime/network/SQLite/IO exceptions cleanly.
/// </summary>
public static partial class BridgeErrorText
{
    [GeneratedRegex(@"[\u4e00-\u9fa5]")]
    private static partial Regex ChineseCharRegex();

    public static string Describe(Exception error, string fallback = "操作失败，请稍后重试。") =>
        DescribeCore(error, viaProxy: false, fallback);

    public static string DescribeProxyOrNetworkError(Exception error, bool viaProxy, string fallback = "网络连接失败，请检查网络或代理设置。") =>
        DescribeCore(error, viaProxy, fallback);

    private static string DescribeCore(Exception error, bool viaProxy, string fallback)
    {
        if (error is null) return fallback;
        string combinedChain = CollectErrorChainText(error);
        bool proxyHint = viaProxy
            || combinedChain.Contains("proxy", StringComparison.OrdinalIgnoreCase)
            || combinedChain.Contains("socks", StringComparison.OrdinalIgnoreCase);

        Exception leaf = UnwrapLeaf(error);
        string raw = (leaf.Message ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        if (string.IsNullOrEmpty(raw))
            raw = (error.Message ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();

        if (proxyHint && IsProxyAuthenticationFailure(combinedChain))
            return "代理认证失败，请检查代理用户名和密码。";

        SqliteException? sqlEx = FindTypedException<SqliteException>(error);
        if (sqlEx is not null) {
            string sqlRaw = (sqlEx.Message ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (sqlEx.SqliteErrorCode is 5 or 6 || sqlRaw.Contains("locked", StringComparison.OrdinalIgnoreCase) || sqlRaw.Contains("busy", StringComparison.OrdinalIgnoreCase))
                return "数据库正忙或被短暂锁定，请稍后重试。";
            if (sqlEx.SqliteErrorCode == 11 || sqlRaw.Contains("malformed", StringComparison.OrdinalIgnoreCase))
                return "数据库文件完整性异常，请先备份并运行数据诊断。";
            if (sqlEx.SqliteErrorCode == 13 || sqlRaw.Contains("disk is full", StringComparison.OrdinalIgnoreCase))
                return "磁盘空间不足，无法写入数据库。";
            return "数据库读写失败，请稍后重试或查看运行日志。";
        }
        SocketException? sock = FindTypedException<SocketException>(error);
        if (sock is not null) {
            if (proxyHint) {
                return sock.SocketErrorCode switch {
                    SocketError.ConnectionRefused => "代理端口拒绝连接，请检查代理软件是否启动及地址与端口是否正确。",
                    SocketError.HostNotFound or SocketError.TryAgain => "代理主机域名解析失败，请检查代理地址配置。",
                    SocketError.TimedOut => "连接代理超时，请检查代理节点状态或防火墙设置。",
                    SocketError.ConnectionReset or SocketError.ConnectionAborted => "与代理服务器的连接被中断，请检查代理协议类型或用户名密码。",
                    SocketError.NetworkUnreachable or SocketError.HostUnreachable => "代理地址不可达，请检查代理地址、端口或局域网连通性。",
                    _ => "代理连接失败，请检查代理地址、端口及网络状态。",
                };
            }
            return sock.SocketErrorCode switch {
                SocketError.ConnectionRefused => "目标服务或代理端口拒绝连接，请确认对应服务已启动。",
                SocketError.HostNotFound or SocketError.TryAgain => "域名解析失败，请检查网络连接或代理设置。",
                SocketError.TimedOut => "网络连接超时，请检查代理或目标服务状态。",
                SocketError.ConnectionReset or SocketError.ConnectionAborted => "连接被对端中断，请稍后重试或切换代理节点。",
                SocketError.NetworkUnreachable or SocketError.HostUnreachable => "网络或目标主机不可达，请检查网络路由与代理配置。",
                _ => "网络连接失败，请检查网络或代理设置。",
            };
        }
        if (leaf is UriFormatException)
            return "地址格式无效，请检查 URL 配置是否正确。";
        if (leaf is PathTooLongException)
            return "文件路径过长，请检查是否存在循环挂载或深层嵌套目录。";

        if (leaf is UnauthorizedAccessException)
            return "没有访问权限，请检查目录授权或文件只读属性。";
        if (leaf is DirectoryNotFoundException)
            return "目标目录不存在或存储设备尚未挂载。";
        if (leaf is FileNotFoundException)
            return "文件不存在、已被移动或所在磁盘已离线。";
        if (leaf is TaskCanceledException or TimeoutException)
            return proxyHint
                ? "通过代理请求超时，请检查代理节点是否可用或网络响应速度。"
                : "请求超时，请检查网络连接、代理状态或磁盘响应速度。";

        if (!string.IsNullOrEmpty(raw) && ChineseCharRegex().IsMatch(raw))
            return raw;

        if (proxyHint)
            return TranslateProxyMessage(combinedChain, raw, fallback);

        return TranslateMessage(raw, fallback);
    }

    private static bool IsProxyAuthenticationFailure(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string lower = text.ToLowerInvariant();
        return lower.Contains("407")
            || lower.Contains("proxy authentication")
            || (lower.Contains("socks") && (lower.Contains("auth") || lower.Contains("credential") || lower.Contains("username") || lower.Contains("password")))
            || (lower.Contains("proxy") && lower.Contains("authentication"));
    }

    private static string TranslateProxyMessage(string combinedChain, string leafRaw, string fallback)
    {
        string lower = combinedChain.ToLowerInvariant();
        if (IsProxyAuthenticationFailure(lower))
            return "代理认证失败，请检查代理用户名和密码。";
        if (lower.Contains("connection refused") || lower.Contains("actively refused"))
            return "代理端口拒绝连接，请检查代理软件是否启动及地址与端口是否正确。";
        if (lower.Contains("network is unreachable") || lower.Contains("host is unreachable") || lower.Contains("no route to host"))
            return "代理地址不可达，请检查代理地址、端口或局域网连通性。";
        if (lower.Contains("no such host") || lower.Contains("name or service not known") || lower.Contains("nodename nor servname"))
            return "代理主机域名解析失败，请检查代理地址配置。";
        if (lower.Contains("timed out") || lower.Contains("timeout") || lower.Contains("canceled"))
            return "通过代理请求超时，请检查代理节点是否可用或网络响应速度。";
        if (lower.Contains("proxy tunnel") || lower.Contains("socks"))
            return "代理通道建立失败，请检查代理地址、端口、协议类型（HTTP / SOCKS5）或用户名密码。";
        return TranslateMessage(leafRaw, fallback);
    }

    private static string CollectErrorChainText(Exception error)
    {
        var parts = new List<string>(4);
        Exception? current = error;
        for (int depth = 0; depth < 6 && current is not null; depth++) {
            string msg = (current.Message ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (!string.IsNullOrEmpty(msg)) parts.Add(msg);
            if (current is AggregateException agg && agg.InnerExceptions.Count > 0)
                current = agg.InnerExceptions[0];
            else
                current = current.InnerException;
        }
        return string.Join(" | ", parts);
    }

    public static string TranslateMessage(string? raw, string fallback = "操作失败，请稍后重试。")
    {
        string text = (raw ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
        if (string.IsNullOrEmpty(text)) return fallback;
        if (ChineseCharRegex().IsMatch(text)) return text;

        string lower = text.ToLowerInvariant();
        if (IsProxyAuthenticationFailure(lower))
            return "代理认证失败，请检查代理用户名和密码。";
        if (lower.Contains("proxy tunnel") || (lower.Contains("socks") && !lower.Contains("ssl") && !lower.Contains("tls")))
            return "代理通道建立失败，请检查代理地址、端口、协议类型（HTTP / SOCKS5）或用户名密码。";
        if (lower.Contains("ssl") || lower.Contains("tls") || lower.Contains("certificate")
            || (lower.Contains("authentication failed") && (lower.Contains("remote party") || lower.Contains("handshake") || lower.Contains("ssl") || lower.Contains("tls") || lower.Contains("cert"))))
            return "安全连接（SSL/TLS）建立失败，请检查代理节点、网络环境或系统时间。";
        if (lower.Contains("authentication failed") || lower.Contains("unauthorized"))
            return "身份认证失败，请检查账号密码、API Key 或 Cookie 配置。";
        if (lower.Contains("connection refused") || lower.Contains("actively refused"))
            return "服务或代理端口拒绝连接，请确认对应服务已启动。";
        if (lower.Contains("network is unreachable") || lower.Contains("host is unreachable") || lower.Contains("no route to host"))
            return "网络或目标主机不可达，请检查网络路由与代理配置。";
        if (lower.Contains("no such host") || lower.Contains("name or service not known") || lower.Contains("nodename nor servname"))
            return "域名解析失败，请检查网络连接或代理设置。";
        if (lower.Contains("timed out") || lower.Contains("timeout") || lower.Contains("canceled"))
            return "请求超时，请检查网络、代理或磁盘响应状态后重试。";
        if (lower.Contains("sqlite") && (lower.Contains("locked") || lower.Contains("busy")))
            return "数据库正忙，请稍后重试。";
        if (lower.Contains("sqlite"))
            return "数据库操作失败，请稍后重试或查看运行日志。";
        if (lower.Contains("invalid uri") || lower.Contains("format of the uri"))
            return "地址格式无效，请检查配置。";
        if (lower.Contains("access to the path") || lower.Contains("permission denied"))
            return "没有文件或目录访问权限，请检查权限设置。";
        if (lower.Contains("no space left") || lower.Contains("not enough space"))
            return "磁盘空间不足，请清理空间后重试。";
        if (lower.Contains("process cannot access the file") || lower.Contains("being used by another process"))
            return "文件正被其他程序占用，请稍后重试。";
        if (lower.Contains("could not find file") || lower.Contains("no such file"))
            return "文件不存在或已被移动。";
        if (lower.Contains("could not find a part of the path"))
            return "目标目录不存在或存储设备未连接。";
        if (lower.Contains("429") || lower.Contains("too many requests"))
            return "请求过于频繁，已被对方限流，请稍后再试。";
        return fallback;
    }

    private static T? FindTypedException<T>(Exception error) where T : Exception
    {
        Exception? current = error;
        for (int depth = 0; depth < 6 && current is not null; depth++) {
            if (current is T typed) return typed;
            if (current is AggregateException agg && agg.InnerExceptions.Count > 0)
                current = agg.InnerExceptions[0];
            else
                current = current.InnerException;
        }
        return null;
    }

    private static Exception UnwrapLeaf(Exception error)
    {
        Exception current = error;
        for (int depth = 0; depth < 6; depth++) {
            if (current is AggregateException agg && agg.InnerExceptions.Count > 0) {
                current = agg.InnerExceptions[0];
                continue;
            }
            if (current.InnerException is not null && !ChineseCharRegex().IsMatch(current.Message ?? string.Empty)) {
                current = current.InnerException;
                continue;
            }
            break;
        }
        return current;
    }
}
