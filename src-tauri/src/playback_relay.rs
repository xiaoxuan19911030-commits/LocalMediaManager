use std::{
    net::{IpAddr, Ipv4Addr},
    path::Path,
};

#[cfg(windows)]
use std::{
    collections::HashMap,
    ffi::c_void,
    io::{Read, Write},
    net::{TcpListener, TcpStream},
    sync::{Arc, Mutex, OnceLock},
    thread,
    time::{Duration, Instant},
};

#[cfg(windows)]
use uuid::Uuid;

#[cfg(windows)]
const MAX_RELAY_ENTRIES: usize = 32;
#[cfg(windows)]
const RELAY_TTL: Duration = Duration::from_secs(12 * 3600);
#[cfg(windows)]
const MAX_HTTP_HEADER_BYTES: usize = 16 * 1024;
#[cfg(windows)]
const STREAM_CHUNK_BYTES: usize = 64 * 1024;

#[derive(Clone, Debug, PartialEq, Eq)]
pub struct UpstreamUrl {
    pub is_https: bool,
    pub host: String,
    pub port: u16,
    pub path_and_query: String,
}

/// Parses and validates an HTTP/HTTPS stream URL for the loopback playback relay.
pub fn parse_upstream_url(raw: &str) -> Result<UpstreamUrl, String> {
    let trimmed = raw.trim();
    if trimmed.is_empty() || trimmed.chars().any(|c| c.is_whitespace() || c.is_control()) {
        return Err("远程播放地址无效。".into());
    }
    let Some((scheme_raw, rest_with_fragment)) = trimmed.split_once("://") else {
        return Err("远程播放地址无效。".into());
    };
    let is_https = match scheme_raw.to_ascii_lowercase().as_str() {
        "https" => true,
        "http" => false,
        _ => return Err("远程播放地址仅支持 HTTP 或 HTTPS。".into()),
    };
    let rest = rest_with_fragment.split('#').next().unwrap_or("");
    let (authority, path_raw) = match rest.find(['/', '?']) {
        Some(idx) => (&rest[..idx], &rest[idx..]),
        None => (rest, "/"),
    };
    if authority.is_empty() || authority.contains('@') {
        return Err("远程播放地址无效。".into());
    }
    let (host, port) = parse_authority(authority, if is_https { 443 } else { 80 })?;
    let path_and_query = if path_raw.is_empty() {
        "/".to_string()
    } else if path_raw.starts_with('?') {
        format!("/{path_raw}")
    } else {
        path_raw.to_string()
    };
    Ok(UpstreamUrl {
        is_https,
        host,
        port,
        path_and_query,
    })
}

fn parse_authority(authority: &str, default_port: u16) -> Result<(String, u16), String> {
    if let Some(after_open) = authority.strip_prefix('[') {
        let Some(close_idx) = after_open.find(']') else {
            return Err("远程播放地址主机格式无效。".into());
        };
        let host = after_open[..close_idx].trim();
        let port_part = &after_open[close_idx + 1..];
        if host.is_empty() {
            return Err("远程播放地址缺少主机名。".into());
        }
        let port = parse_optional_port(port_part, default_port)?;
        return Ok((host.to_string(), port));
    }
    match authority.rsplit_once(':') {
        Some((host, port_str)) => {
            if host.is_empty() || host.contains(':') {
                return Err("远程播放地址主机格式无效。".into());
            }
            let port = port_str
                .parse::<u16>()
                .ok()
                .filter(|&p| p > 0)
                .ok_or_else(|| "远程播放地址端口无效。".to_string())?;
            Ok((host.to_string(), port))
        }
        None => Ok((authority.to_string(), default_port)),
    }
}

fn parse_optional_port(port_part: &str, default_port: u16) -> Result<u16, String> {
    if port_part.is_empty() {
        return Ok(default_port);
    }
    let Some(port_str) = port_part.strip_prefix(':') else {
        return Err("远程播放地址端口无效。".into());
    };
    port_str
        .parse::<u16>()
        .ok()
        .filter(|&p| p > 0)
        .ok_or_else(|| "远程播放地址端口无效。".to_string())
}

/// Returns true for localhost, `.local` mDNS hosts, loopback, RFC1918, and link-local IPs
/// so LAN playback bypasses any configured Windows system proxy.
pub fn is_private_or_local_host(host: &str) -> bool {
    let trimmed = host.trim().trim_start_matches('[').trim_end_matches(']');
    if trimmed.eq_ignore_ascii_case("localhost") || trimmed.to_ascii_lowercase().ends_with(".local") {
        return true;
    }
    match trimmed.parse::<IpAddr>() {
        Ok(IpAddr::V4(ipv4)) => is_private_or_local_ipv4(ipv4),
        Ok(IpAddr::V6(ipv6)) => {
            if let Some(mapped) = ipv6.to_ipv4_mapped() {
                return is_private_or_local_ipv4(mapped);
            }
            let segments = ipv6.segments();
            ipv6.is_loopback()
                || (segments[0] & 0xfe00) == 0xfc00
                || (segments[0] & 0xffc0) == 0xfe80
        }
        Err(_) => false,
    }
}

fn is_private_or_local_ipv4(ip: Ipv4Addr) -> bool {
    ip.is_loopback() || ip.is_private() || ip.is_link_local()
}

pub fn is_xmp_player(path: &Path) -> bool {
    path.file_name()
        .and_then(|name| name.to_str())
        .is_some_and(|name| name.eq_ignore_ascii_case("xmp.exe"))
}

pub fn encode_base64_standard(input: &[u8]) -> String {
    const TABLE: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut out = String::with_capacity(input.len().div_ceil(3) * 4);
    for chunk in input.chunks(3) {
        let b0 = chunk[0];
        let b1 = if chunk.len() > 1 { chunk[1] } else { 0 };
        let b2 = if chunk.len() > 2 { chunk[2] } else { 0 };
        let triple = ((b0 as u32) << 16) | ((b1 as u32) << 8) | (b2 as u32);
        out.push(TABLE[((triple >> 18) & 0x3f) as usize] as char);
        out.push(TABLE[((triple >> 12) & 0x3f) as usize] as char);
        out.push(if chunk.len() > 1 {
            TABLE[((triple >> 6) & 0x3f) as usize] as char
        } else {
            '='
        });
        out.push(if chunk.len() > 2 {
            TABLE[(triple & 0x3f) as usize] as char
        } else {
            '='
        });
    }
    out
}

/// 迅雷影音 7's `parseCommandLine` skips positional `http://`/`https://` arguments,
/// while `getP2pUrlFunc` accepts `thunder://` and feeds the decoded HTTP stream URL to APlayer.
pub fn encode_thunder_url(url: &str) -> String {
    let wrapped = format!("AA{url}ZZ");
    format!("thunder://{}", encode_base64_standard(wrapped.as_bytes()))
}

pub fn extract_relay_token(request_target: &str) -> Option<&str> {
    let path = request_target.split('?').next().unwrap_or("");
    let rest = path.strip_prefix("/stream/")?;
    let (token, filename) = rest.split_once('/')?;
    if filename.is_empty()
        || filename.contains('/')
        || !(16..=64).contains(&token.len())
        || !token.bytes().all(|b| b.is_ascii_hexdigit())
    {
        return None;
    }
    Some(token)
}

pub fn is_forwardable_request_header(name: &str) -> bool {
    name.eq_ignore_ascii_case("range")
        || name.eq_ignore_ascii_case("if-range")
        || name.eq_ignore_ascii_case("if-modified-since")
        || name.eq_ignore_ascii_case("if-none-match")
}

pub fn is_forwardable_response_header(name: &str) -> bool {
    name.eq_ignore_ascii_case("content-type")
        || name.eq_ignore_ascii_case("content-length")
        || name.eq_ignore_ascii_case("content-range")
        || name.eq_ignore_ascii_case("accept-ranges")
        || name.eq_ignore_ascii_case("etag")
        || name.eq_ignore_ascii_case("last-modified")
        || name.eq_ignore_ascii_case("cache-control")
}

pub fn redact_relay_url(url: &str) -> String {
    let Some(prefix_idx) = url.find("/stream/") else {
        return url.to_string();
    };
    let origin = &url[..prefix_idx];
    let after_stream = &url[prefix_idx + "/stream/".len()..];
    let filename = after_stream.split('/').nth(1).unwrap_or("");
    let ext = filename
        .rsplit_once('.')
        .map(|(_, e)| format!(".{e}"))
        .unwrap_or_default();
    format!("{origin}/stream/REDACTED/lmm-REDACTED{ext}")
}

#[cfg(windows)]
#[derive(Clone, Debug)]
struct RelayEntry {
    upstream: UpstreamUrl,
    created_at: Instant,
}

#[cfg(windows)]
pub struct RemoteStreamRelay {
    port: u16,
    entries: Arc<Mutex<HashMap<String, RelayEntry>>>,
}

#[cfg(windows)]
static RELAY: OnceLock<Result<RemoteStreamRelay, String>> = OnceLock::new();

#[cfg(windows)]
pub fn register_remote_stream(upstream_url: &str, normalized_extension: &str) -> Result<String, String> {
    let relay = RELAY.get_or_init(RemoteStreamRelay::start);
    match relay {
        Ok(instance) => instance.register(upstream_url, normalized_extension),
        Err(error) => Err(error.clone()),
    }
}

#[cfg(windows)]
impl RemoteStreamRelay {
    pub fn start() -> Result<Self, String> {
        let listener = TcpListener::bind(("127.0.0.1", 0))
            .map_err(|e| format!("本机播放转发监听启动失败：{e}"))?;
        let port = listener
            .local_addr()
            .map_err(|e| format!("无法获取本机播放转发端口：{e}"))?
            .port();
        let entries: Arc<Mutex<HashMap<String, RelayEntry>>> = Arc::new(Mutex::new(HashMap::new()));
        let accept_entries = Arc::clone(&entries);
        thread::Builder::new()
            .name("lmm-playback-relay".into())
            .spawn(move || {
                for incoming in listener.incoming() {
                    let Ok(stream) = incoming else {
                        continue;
                    };
                    let conn_entries = Arc::clone(&accept_entries);
                    let _ = thread::Builder::new()
                        .name("lmm-playback-relay-conn".into())
                        .spawn(move || handle_client(stream, conn_entries));
                }
            })
            .map_err(|e| format!("本机播放转发线程启动失败：{e}"))?;
        Ok(Self { port, entries })
    }

    pub fn register(&self, upstream_url: &str, normalized_extension: &str) -> Result<String, String> {
        let upstream = parse_upstream_url(upstream_url)?;
        let token = Uuid::new_v4().simple().to_string();
        let ext = if normalized_extension.starts_with('.') {
            normalized_extension
        } else {
            ".mp4"
        };
        let filename = format!("lmm-{}{}", &token[..8], ext);
        let now = Instant::now();
        {
            let mut guard = self.entries.lock().unwrap_or_else(|p| p.into_inner());
            guard.retain(|_, entry| now.saturating_duration_since(entry.created_at) < RELAY_TTL);
            while guard.len() >= MAX_RELAY_ENTRIES {
                let oldest = guard
                    .iter()
                    .min_by_key(|(_, entry)| entry.created_at)
                    .map(|(key, _)| key.clone());
                if let Some(key) = oldest {
                    guard.remove(&key);
                } else {
                    break;
                }
            }
            guard.insert(
                token.clone(),
                RelayEntry {
                    upstream,
                    created_at: now,
                },
            );
        }
        Ok(format!(
            "http://127.0.0.1:{}/stream/{token}/{filename}",
            self.port
        ))
    }
}

#[cfg(windows)]
fn write_simple_http_error(stream: &mut TcpStream, status_line: &str, extra_headers: &str) {
    let payload = format!(
        "HTTP/1.1 {status_line}\r\n{extra_headers}Content-Length: 0\r\nConnection: close\r\n\r\n"
    );
    let _ = stream.write_all(payload.as_bytes());
    let _ = stream.flush();
}

#[cfg(windows)]
fn handle_client(mut stream: TcpStream, entries: Arc<Mutex<HashMap<String, RelayEntry>>>) {
    let _ = stream.set_read_timeout(Some(Duration::from_secs(15)));
    let _ = stream.set_nodelay(true);

    let mut buffer = Vec::with_capacity(2048);
    let mut chunk = [0u8; 1024];
    let mut header_end = None;
    while buffer.len() < MAX_HTTP_HEADER_BYTES {
        match stream.read(&mut chunk) {
            Ok(0) => break,
            Ok(read) => {
                buffer.extend_from_slice(&chunk[..read]);
                if let Some(pos) = buffer.windows(4).position(|w| w == b"\r\n\r\n") {
                    header_end = Some(pos);
                    break;
                }
            }
            Err(_) => return,
        }
    }
    let Some(end) = header_end else {
        write_simple_http_error(&mut stream, "400 Bad Request", "");
        return;
    };
    let Ok(header_text) = std::str::from_utf8(&buffer[..end]) else {
        write_simple_http_error(&mut stream, "400 Bad Request", "");
        return;
    };
    let mut lines = header_text.split("\r\n");
    let Some(request_line) = lines.next() else {
        write_simple_http_error(&mut stream, "400 Bad Request", "");
        return;
    };
    let mut parts = request_line.split_whitespace();
    let (Some(method), Some(target), Some(_version)) = (parts.next(), parts.next(), parts.next()) else {
        write_simple_http_error(&mut stream, "400 Bad Request", "");
        return;
    };
    if method != "GET" && method != "HEAD" {
        write_simple_http_error(&mut stream, "405 Method Not Allowed", "Allow: GET, HEAD\r\n");
        return;
    }
    let Some(token) = extract_relay_token(target) else {
        write_simple_http_error(&mut stream, "404 Not Found", "");
        return;
    };
    let entry = {
        let now = Instant::now();
        let mut guard = entries.lock().unwrap_or_else(|p| p.into_inner());
        guard.retain(|_, item| now.saturating_duration_since(item.created_at) < RELAY_TTL);
        guard.get(token).cloned()
    };
    let Some(entry) = entry else {
        write_simple_http_error(&mut stream, "404 Not Found", "");
        return;
    };

    let mut forwarded_headers = Vec::new();
    for line in lines {
        if let Some((name, value)) = line.split_once(':') {
            let trimmed_name = name.trim();
            let trimmed_val = value.trim();
            if is_forwardable_request_header(trimmed_name)
                && !trimmed_val.chars().any(|c| c == '\r' || c == '\n' || c == '\0')
            {
                forwarded_headers.push((trimmed_name.to_string(), trimmed_val.to_string()));
            }
        }
    }

    // Clear socket timeouts before streaming long-lived media ranges so paused players
    // do not get disconnected while waiting.
    let _ = stream.set_read_timeout(None);
    let _ = stream.set_write_timeout(None);
    proxy_via_winhttp(&mut stream, method, &entry.upstream, &forwarded_headers);
}

#[cfg(windows)]
struct WinHttpHandle(*mut c_void);

#[cfg(windows)]
impl WinHttpHandle {
    fn from_raw(raw: *mut c_void) -> Option<Self> {
        if raw.is_null() { None } else { Some(Self(raw)) }
    }

    fn raw(&self) -> *mut c_void {
        self.0
    }
}

#[cfg(windows)]
impl Drop for WinHttpHandle {
    fn drop(&mut self) {
        if !self.0.is_null() {
            unsafe {
                let _ = windows_sys::Win32::Networking::WinHttp::WinHttpCloseHandle(self.0);
            }
        }
    }
}

#[cfg(windows)]
fn to_wide_nul(value: &str) -> Vec<u16> {
    value.encode_utf16().chain(std::iter::once(0)).collect()
}

#[cfg(windows)]
fn http_reason_phrase(status: u32) -> &'static str {
    match status {
        200 => "OK",
        206 => "Partial Content",
        304 => "Not Modified",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        412 => "Precondition Failed",
        416 => "Range Not Satisfiable",
        500 => "Internal Server Error",
        502 => "Bad Gateway",
        503 => "Service Unavailable",
        504 => "Gateway Timeout",
        _ => "OK",
    }
}

#[cfg(windows)]
fn proxy_via_winhttp(
    stream: &mut TcpStream,
    method: &str,
    upstream: &UpstreamUrl,
    forwarded_headers: &[(String, String)],
) {
    use windows_sys::Win32::Networking::WinHttp::{
        WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_ACCESS_TYPE_NO_PROXY,
        WINHTTP_ADDREQ_FLAG_ADD, WINHTTP_ADDREQ_FLAG_REPLACE, WINHTTP_DISABLE_REDIRECTS,
        WINHTTP_FLAG_SECURE, WINHTTP_OPTION_DISABLE_FEATURE, WINHTTP_QUERY_FLAG_NUMBER,
        WINHTTP_QUERY_RAW_HEADERS_CRLF, WINHTTP_QUERY_STATUS_CODE, WinHttpAddRequestHeaders,
        WinHttpConnect, WinHttpOpen, WinHttpOpenRequest, WinHttpQueryHeaders, WinHttpReadData,
        WinHttpReceiveResponse, WinHttpSendRequest, WinHttpSetOption, WinHttpSetTimeouts,
    };

    let access_type = if is_private_or_local_host(&upstream.host) {
        WINHTTP_ACCESS_TYPE_NO_PROXY
    } else {
        WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY
    };
    let agent = to_wide_nul("LMM-PlaybackRelay/1.0");
    let Some(session) = WinHttpHandle::from_raw(unsafe {
        WinHttpOpen(agent.as_ptr(), access_type, std::ptr::null(), std::ptr::null(), 0)
    }) else {
        write_simple_http_error(stream, "502 Bad Gateway", "");
        return;
    };
    unsafe {
        let _ = WinHttpSetTimeouts(session.raw(), 10_000, 10_000, 15_000, 30_000);
    }

    let host_w = to_wide_nul(&upstream.host);
    let Some(connect) = WinHttpHandle::from_raw(unsafe {
        WinHttpConnect(session.raw(), host_w.as_ptr(), upstream.port, 0)
    }) else {
        write_simple_http_error(stream, "502 Bad Gateway", "");
        return;
    };

    let method_w = to_wide_nul(method);
    let path_w = to_wide_nul(&upstream.path_and_query);
    let req_flags = if upstream.is_https { WINHTTP_FLAG_SECURE } else { 0 };
    let Some(req) = WinHttpHandle::from_raw(unsafe {
        WinHttpOpenRequest(
            connect.raw(),
            method_w.as_ptr(),
            path_w.as_ptr(),
            std::ptr::null(),
            std::ptr::null(),
            std::ptr::null(),
            req_flags,
        )
    }) else {
        write_simple_http_error(stream, "502 Bad Gateway", "");
        return;
    };

    let disable_redirects = WINHTTP_DISABLE_REDIRECTS;
    unsafe {
        let _ = WinHttpSetOption(
            req.raw(),
            WINHTTP_OPTION_DISABLE_FEATURE,
            (&disable_redirects as *const u32).cast(),
            std::mem::size_of::<u32>() as u32,
        );
    }

    for (name, value) in forwarded_headers {
        let header_line = to_wide_nul(&format!("{name}: {value}\r\n"));
        unsafe {
            let _ = WinHttpAddRequestHeaders(
                req.raw(),
                header_line.as_ptr(),
                u32::MAX,
                WINHTTP_ADDREQ_FLAG_ADD | WINHTTP_ADDREQ_FLAG_REPLACE,
            );
        }
    }

    let sent = unsafe {
        WinHttpSendRequest(
            req.raw(),
            std::ptr::null(),
            0,
            std::ptr::null(),
            0,
            0,
            0,
        )
    };
    if sent == 0 || unsafe { WinHttpReceiveResponse(req.raw(), std::ptr::null_mut()) } == 0 {
        write_simple_http_error(stream, "502 Bad Gateway", "");
        return;
    }

    let mut status_code: u32 = 0;
    let mut status_len: u32 = std::mem::size_of::<u32>() as u32;
    if unsafe {
        WinHttpQueryHeaders(
            req.raw(),
            WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER,
            std::ptr::null(),
            (&mut status_code as *mut u32).cast(),
            &mut status_len,
            std::ptr::null_mut(),
        )
    } == 0
    {
        write_simple_http_error(stream, "502 Bad Gateway", "");
        return;
    }

    let mut raw_bytes: u32 = 0;
    unsafe {
        let _ = WinHttpQueryHeaders(
            req.raw(),
            WINHTTP_QUERY_RAW_HEADERS_CRLF,
            std::ptr::null(),
            std::ptr::null_mut(),
            &mut raw_bytes,
            std::ptr::null_mut(),
        );
    }
    let mut header_block = String::new();
    if raw_bytes > 0 {
        let wchar_len = (raw_bytes as usize).div_ceil(2) + 1;
        let mut raw_buf = vec![0u16; wchar_len];
        if unsafe {
            WinHttpQueryHeaders(
                req.raw(),
                WINHTTP_QUERY_RAW_HEADERS_CRLF,
                std::ptr::null(),
                raw_buf.as_mut_ptr().cast(),
                &mut raw_bytes,
                std::ptr::null_mut(),
            )
        } != 0
        {
            let used_wchars = (raw_bytes as usize / 2).min(raw_buf.len());
            header_block = String::from_utf16_lossy(&raw_buf[..used_wchars]);
        }
    }

    let mut response_head = format!(
        "HTTP/1.1 {status_code} {}\r\n",
        http_reason_phrase(status_code)
    );
    for line in header_block.split("\r\n") {
        let Some((name, value)) = line.split_once(':') else {
            continue;
        };
        let trimmed_name = name.trim();
        let trimmed_val = value.trim();
        if is_forwardable_response_header(trimmed_name)
            && !trimmed_val.chars().any(|c| c == '\r' || c == '\n' || c == '\0')
        {
            response_head.push_str(trimmed_name);
            response_head.push_str(": ");
            response_head.push_str(trimmed_val);
            response_head.push_str("\r\n");
        }
    }
    response_head.push_str("Connection: close\r\n\r\n");

    if stream.write_all(response_head.as_bytes()).is_err() || stream.flush().is_err() {
        return;
    }
    if method == "HEAD" {
        return;
    }

    // Allow indefinite pause while reading long-lived media streams.
    unsafe {
        let _ = WinHttpSetTimeouts(req.raw(), 10_000, 10_000, 15_000, 0);
    }
    let mut read_buf = vec![0u8; STREAM_CHUNK_BYTES];
    loop {
        let mut bytes_read: u32 = 0;
        let ok = unsafe {
            WinHttpReadData(
                req.raw(),
                read_buf.as_mut_ptr().cast(),
                read_buf.len() as u32,
                &mut bytes_read,
            )
        };
        if ok == 0 || bytes_read == 0 {
            break;
        }
        if stream.write_all(&read_buf[..bytes_read as usize]).is_err() {
            break;
        }
    }
    let _ = stream.flush();
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parse_upstream_url_handles_ipv4_ipv6_ports_queries_and_rejections() {
        assert_eq!(
            parse_upstream_url("https://192.168.10.21:47931/api/videos/1/stream?ticket=abc#frag").unwrap(),
            UpstreamUrl {
                is_https: true,
                host: "192.168.10.21".into(),
                port: 47931,
                path_and_query: "/api/videos/1/stream?ticket=abc".into(),
            }
        );
        assert_eq!(
            parse_upstream_url("http://[::1]:8080/video").unwrap(),
            UpstreamUrl {
                is_https: false,
                host: "::1".into(),
                port: 8080,
                path_and_query: "/video".into(),
            }
        );
        assert_eq!(
            parse_upstream_url("HTTPS://media.example.com").unwrap(),
            UpstreamUrl {
                is_https: true,
                host: "media.example.com".into(),
                port: 443,
                path_and_query: "/".into(),
            }
        );
        assert!(parse_upstream_url("ftp://192.168.10.21/video.mp4").is_err());
        assert!(parse_upstream_url("https://user@192.168.10.21/video.mp4").is_err());
        assert!(parse_upstream_url("https://192.168.10.21:0/video.mp4").is_err());
        assert!(parse_upstream_url("https://192.168.10.21/video name.mp4").is_err());
        assert!(parse_upstream_url("").is_err());
    }

    #[test]
    fn private_and_local_host_detection_matches_lan_and_rejects_public_hosts() {
        assert!(is_private_or_local_host("127.0.0.1"));
        assert!(is_private_or_local_host("192.168.10.21"));
        assert!(is_private_or_local_host("10.0.0.5"));
        assert!(is_private_or_local_host("172.16.0.1"));
        assert!(is_private_or_local_host("169.254.1.2"));
        assert!(is_private_or_local_host("localhost"));
        assert!(is_private_or_local_host("nas.local"));
        assert!(is_private_or_local_host("::1"));
        assert!(is_private_or_local_host("fd00::1"));

        assert!(!is_private_or_local_host("8.8.8.8"));
        assert!(!is_private_or_local_host("172.32.0.1"));
        assert!(!is_private_or_local_host("example.com"));
    }

    #[test]
    fn thunder_encoding_and_xmp_detection_match_verified_xmp_format() {
        assert!(is_xmp_player(Path::new(r"D:\软件\迅雷影音\Xmp\Program\Xmp.exe")));
        assert!(is_xmp_player(Path::new("xmp.exe")));
        assert!(!is_xmp_player(Path::new(r"C:\Program Files\Windows Media Player\wmplayer.exe")));
        assert_eq!(
            encode_thunder_url("http://127.0.0.1:9/v.mp4"),
            "thunder://QUFodHRwOi8vMTI3LjAuMC4xOjkvdi5tcDRaWg=="
        );
    }

    #[test]
    fn relay_token_extraction_header_allowlist_and_redaction_work() {
        assert_eq!(
            extract_relay_token("/stream/0123456789abcdef0123456789abcdef/lmm-01234567.mp4?foo=bar"),
            Some("0123456789abcdef0123456789abcdef")
        );
        assert_eq!(extract_relay_token("/stream/short/lmm.mp4"), None);
        assert_eq!(extract_relay_token("/stream/0123456789abcdef/"), None);
        assert_eq!(extract_relay_token("/api/videos/1/stream"), None);

        assert!(is_forwardable_request_header("Range"));
        assert!(!is_forwardable_request_header("Authorization"));
        assert!(is_forwardable_response_header("Content-Range"));
        assert!(!is_forwardable_response_header("Set-Cookie"));

        assert_eq!(
            redact_relay_url("http://127.0.0.1:50000/stream/0123456789abcdef0123456789abcdef/lmm-01234567.mkv"),
            "http://127.0.0.1:50000/stream/REDACTED/lmm-REDACTED.mkv"
        );
    }

    #[cfg(windows)]
    fn read_http_response(stream: &mut TcpStream) -> (u16, String, Vec<u8>) {
        let mut raw = Vec::new();
        let _ = stream.read_to_end(&mut raw);
        let sep = raw
            .windows(4)
            .position(|w| w == b"\r\n\r\n")
            .expect("HTTP header separator missing");
        let head = String::from_utf8_lossy(&raw[..sep]).to_string();
        let status = head
            .lines()
            .next()
            .and_then(|l| l.split_whitespace().nth(1))
            .and_then(|s| s.parse::<u16>().ok())
            .expect("HTTP status code missing");
        (status, head, raw[sep + 4..].to_vec())
    }

    #[cfg(windows)]
    fn send_relay_request(port: u16, request: &str) -> (u16, String, Vec<u8>) {
        let mut client = TcpStream::connect(("127.0.0.1", port)).unwrap();
        client.set_read_timeout(Some(Duration::from_secs(5))).unwrap();
        client.write_all(request.as_bytes()).unwrap();
        client.flush().unwrap();
        read_http_response(&mut client)
    }

    #[cfg(windows)]
    #[test]
    fn loopback_relay_streams_head_range_full_get_and_rejects_bad_tokens_and_methods() {
        let payload: Vec<u8> = (0..=255u8).cycle().take(16 * 1024).collect();
        let listener = TcpListener::bind(("127.0.0.1", 0)).unwrap();
        let upstream_port = listener.local_addr().unwrap().port();
        let upstream_payload = payload.clone();

        thread::spawn(move || {
            for incoming in listener.incoming() {
                let Ok(mut conn) = incoming else { break };
                let mut req_buf = vec![0u8; 4096];
                let n = conn.read(&mut req_buf).unwrap_or(0);
                if n == 0 {
                    continue;
                }
                let text = String::from_utf8_lossy(&req_buf[..n]);
                let mut lines = text.split("\r\n");
                let req_line = lines.next().unwrap_or("");
                let method = req_line.split_whitespace().next().unwrap_or("GET");
                let range = lines.find_map(|l| {
                    let (k, v) = l.split_once(':')?;
                    k.trim().eq_ignore_ascii_case("range").then(|| v.trim().to_string())
                });

                if method == "HEAD" {
                    let hdr = format!(
                        "HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nContent-Length: {}\r\nAccept-Ranges: bytes\r\nConnection: close\r\n\r\n",
                        upstream_payload.len()
                    );
                    let _ = conn.write_all(hdr.as_bytes());
                } else if let Some(range_val) = range.and_then(|r| r.strip_prefix("bytes=").map(str::to_string)) {
                    let (s, e) = range_val.split_once('-').unwrap();
                    let start: usize = s.parse().unwrap();
                    let end: usize = if e.is_empty() {
                        upstream_payload.len() - 1
                    } else {
                        e.parse::<usize>().unwrap().min(upstream_payload.len() - 1)
                    };
                    let slice = &upstream_payload[start..=end];
                    let hdr = format!(
                        "HTTP/1.1 206 Partial Content\r\nContent-Type: video/mp4\r\nContent-Length: {}\r\nContent-Range: bytes {}-{}/{}\r\nAccept-Ranges: bytes\r\nConnection: close\r\n\r\n",
                        slice.len(),
                        start,
                        end,
                        upstream_payload.len()
                    );
                    let _ = conn.write_all(hdr.as_bytes());
                    let _ = conn.write_all(slice);
                } else {
                    let hdr = format!(
                        "HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nContent-Length: {}\r\nAccept-Ranges: bytes\r\nConnection: close\r\n\r\n",
                        upstream_payload.len()
                    );
                    let _ = conn.write_all(hdr.as_bytes());
                    let _ = conn.write_all(&upstream_payload);
                }
            }
        });

        let relay = RemoteStreamRelay::start().unwrap();
        let relay_url = relay
            .register(
                &format!("http://127.0.0.1:{upstream_port}/api/videos/1/stream?ticket=secret"),
                ".mp4",
            )
            .unwrap();
        let path_part = relay_url
            .strip_prefix(&format!("http://127.0.0.1:{}", relay.port))
            .unwrap();
        assert!(path_part.ends_with(".mp4"));

        let (status, head, body) = send_relay_request(
            relay.port,
            &format!("HEAD {path_part} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"),
        );
        assert_eq!(status, 200);
        assert!(head.contains("Content-Type: video/mp4"));
        assert!(head.contains("Accept-Ranges: bytes"));
        assert!(body.is_empty());

        let (status, head, body) = send_relay_request(
            relay.port,
            &format!(
                "GET {path_part} HTTP/1.1\r\nHost: 127.0.0.1\r\nRange: bytes=10-29\r\nConnection: close\r\n\r\n"
            ),
        );
        assert_eq!(status, 206);
        assert!(head.contains(&format!("Content-Range: bytes 10-29/{}", payload.len())));
        assert_eq!(body, payload[10..=29]);

        let (status, _head, body) = send_relay_request(
            relay.port,
            &format!("GET {path_part} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"),
        );
        assert_eq!(status, 200);
        assert_eq!(body, payload);

        let (status, _, _) = send_relay_request(
            relay.port,
            "GET /stream/00000000000000000000000000000000/lmm-bad.mp4 HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n",
        );
        assert_eq!(status, 404);

        let (status, _, _) = send_relay_request(
            relay.port,
            &format!("POST {path_part} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"),
        );
        assert_eq!(status, 405);
    }

    #[cfg(windows)]
    #[test]
    #[ignore = "Requires LMM_TEST_RELAY_UPSTREAM_URL pointing to a live Remote Edge endpoint"]
    fn live_winhttp_tls_health_verification() {
        let upstream = std::env::var("LMM_TEST_RELAY_UPSTREAM_URL")
            .expect("LMM_TEST_RELAY_UPSTREAM_URL env var is required");
        let relay = RemoteStreamRelay::start().unwrap();
        let relay_url = relay.register(&upstream, ".json").unwrap();
        let path_part = relay_url
            .strip_prefix(&format!("http://127.0.0.1:{}", relay.port))
            .unwrap();
        let (status, _head, body) = send_relay_request(
            relay.port,
            &format!("GET {path_part} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n"),
        );
        assert_eq!(status, 200);
        let text = String::from_utf8(body).unwrap();
        assert!(text.contains("\"product\":\"Local Media Manager\""), "unexpected body: {text}");
    }
}
