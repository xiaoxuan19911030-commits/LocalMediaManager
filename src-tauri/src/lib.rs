use std::{fs::{self, OpenOptions}, io::{Read, Write}, net::{SocketAddr, TcpStream}, path::{Path, PathBuf}, process::{Child, Command, Stdio}, sync::Mutex, thread, time::{Duration, Instant}};
use tauri::{AppHandle, Emitter, Manager, RunEvent, menu::{Menu, MenuItem}, tray::{MouseButton, MouseButtonState, TrayIconBuilder, TrayIconEvent}};
use uuid::Uuid;
use serde::{Deserialize, Serialize};

#[cfg(windows)]
use std::os::windows::process::CommandExt;

struct BridgeProcess(Mutex<Option<Child>>);
struct BridgeSessionToken(Mutex<String>);
struct BridgeLifecycle(Mutex<()>);

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct ClientRuntimeSettings {
    server_mode: String,
    server_url: String,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct ClientPlaybackSettings {
    player_path: String,
    use_system_default: bool,
}

impl Default for ClientPlaybackSettings {
    fn default() -> Self { Self { player_path: String::new(), use_system_default: true } }
}

impl Default for ClientRuntimeSettings {
    fn default() -> Self { Self { server_mode: "Local".into(), server_url: "http://127.0.0.1:47831".into() } }
}

fn runtime_root(app: &AppHandle) -> PathBuf {
    std::env::var_os("LMM_RUNTIME_ROOT").map(PathBuf::from).unwrap_or_else(|| app.path().app_config_dir().unwrap_or_else(|_| PathBuf::from("runtime")).join("runtime"))
}

fn read_runtime(app: &AppHandle) -> ClientRuntimeSettings {
    let path = runtime_root(app).join("client-runtime.json");
    let Ok(bytes) = fs::read(&path) else { return ClientRuntimeSettings::default() };
    serde_json::from_slice(&bytes).unwrap_or_default()
}

fn remote_secrets_path(app: &AppHandle) -> PathBuf { runtime_root(app).join("remote-device-secrets.dpapi") }

fn clear_remote_auth_secrets(app: &AppHandle) -> Result<(), String> {
    let path = remote_secrets_path(&app);
    match fs::remove_file(path) { Ok(()) => Ok(()), Err(error) if error.kind() == std::io::ErrorKind::NotFound => Ok(()), Err(error) => Err(error.to_string()) }
}

#[tauri::command]
fn get_client_runtime(app: AppHandle) -> ClientRuntimeSettings { read_runtime(&app) }

fn persist_runtime(app: &AppHandle, value: &ClientRuntimeSettings) -> Result<(), String> {
    let root = runtime_root(app); fs::create_dir_all(&root).map_err(|e| e.to_string())?;
    let path = root.join("client-runtime.json"); let tmp = root.join("client-runtime.json.tmp");
    let bytes = serde_json::to_vec_pretty(value).map_err(|e| e.to_string())?;
    fs::write(&tmp, bytes).map_err(|e| e.to_string())?; fs::rename(&tmp, &path).map_err(|e| e.to_string())
}

fn normalized_runtime(settings: ClientRuntimeSettings) -> Result<ClientRuntimeSettings, String> {
    let mode = if settings.server_mode.eq_ignore_ascii_case("Remote") { "Remote" } else { "Local" };
    let url = settings.server_url.trim().trim_end_matches('/').to_string();
    if mode == "Remote" && !(url.starts_with("http://") || url.starts_with("https://")) { return Err("Remote Server URL 必须使用 http 或 https。".into()); }
    Ok(ClientRuntimeSettings { server_mode: mode.into(), server_url: if mode == "Local" { "http://127.0.0.1:47831".into() } else { url } })
}

fn data_root(app: &AppHandle) -> Result<PathBuf, String> {
    if let Some(value) = std::env::var_os("LMM_DATA_ROOT") {
        let value = PathBuf::from(value);
        if !value.as_os_str().is_empty() { return Ok(value); }
    }
    app.path().app_local_data_dir()
        .map(|path| path.join("数据"))
        .map_err(|error| format!("无法确定本地数据目录：{error}"))
}

fn ensure_data_root(root: &Path) -> Result<(), String> {
    for child in ["data", "config", "logs"] {
        fs::create_dir_all(root.join(child)).map_err(|error| format!("无法创建本地数据目录 {}：{error}", root.join(child).display()))?;
    }
    Ok(())
}

fn log_root(app: &AppHandle) -> PathBuf {
    std::env::var_os("LMM_LOG_ROOT").map(PathBuf::from).unwrap_or_else(|| {
        app.path().app_local_data_dir().map(|path| path.join("logs")).unwrap_or_else(|_| PathBuf::from("logs"))
    })
}

fn run_local_migration(app: &AppHandle, root: &Path) -> Result<(), String> {
    if !root.join("data").join("LocalMediaManager.db").is_file() { return Ok(()); }
    let Some(path) = migration_candidates_from(app).into_iter().find(|path| path.is_file()) else { return Ok(()); };
    let mut command = Command::new(path);
    command.args(["upgrade", "--confirm"]);
    command.env("LMM_NEXT_DATA_ROOT", root);
    command.env("LMM_LEGACY_ROOT", root);
    configure_release_process(&mut command, &log_root(app).join("migration.log")).map_err(|error| format!("数据库升级日志初始化失败：{error}"))?;
    let status = command.status().map_err(|error| format!("数据库升级启动失败：{error}"))?;
    if !status.success() { return Err(format!("数据库升级失败：{status}")); }
    Ok(())
}

fn spawn_local_bridge(app: &AppHandle, root: &Path) -> Result<(Child, String), String> {
    let token = Uuid::new_v4().simple().to_string();
    let path = bridge_candidates_from(app).into_iter().find(|path| path.is_file()).ok_or_else(|| "Bridge 启动失败：未找到 Bridge 程序。".to_string())?;
    let mut command = Command::new(path);
    command.env("LMM_BRIDGE_TOKEN", &token);
    command.env("LMM_DATA_ROOT", root);
    command.env("LMM_LEGACY_ROOT", root);
    configure_release_process(&mut command, &log_root(app).join("bridge.log")).map_err(|error| format!("Bridge 日志初始化失败：{error}"))?;
    let child = command.spawn().map_err(|error| format!("Bridge 启动失败：{error}"))?;
    Ok((child, token))
}

fn wait_for_local_bridge(process: &BridgeProcess, timeout: Duration) -> Result<(), String> {
    let deadline = Instant::now() + timeout;
    loop {
        if bridge_port_state() == BridgePortState::LocalMediaManager { return Ok(()); }
        if let Ok(mut guard) = process.0.lock() {
            if let Some(child) = guard.as_mut() {
                if let Ok(Some(status)) = child.try_wait() {
                    *guard = None;
                    return Err(format!("Bridge 启动后退出：{status}"));
                }
            } else {
                return Err("本地 Bridge 未运行。".into());
            }
        } else {
            return Err("无法检查本地 Bridge 状态。".into());
        }
        if Instant::now() >= deadline { return Err("等待本地 Bridge 健康超时，请查看 bridge.log。".into()); }
        thread::sleep(Duration::from_millis(100));
    }
}
fn stop_managed_bridge(process: &BridgeProcess) {
    if let Ok(mut guard) = process.0.lock() {
        if let Some(mut child) = guard.take() { let _ = child.kill(); let _ = child.wait(); }
    }
}

#[tauri::command]
fn save_client_runtime(app: AppHandle, settings: ClientRuntimeSettings, process: tauri::State<'_, BridgeProcess>, token: tauri::State<'_, BridgeSessionToken>, lifecycle: tauri::State<'_, BridgeLifecycle>) -> Result<ClientRuntimeSettings, String> {
    let value = normalized_runtime(settings)?;
    let _transition = lifecycle.0.lock().map_err(|_| "运行时切换锁不可用。".to_string())?;
    let current = read_runtime(&app);
    let mut started_here = false;
    if value.server_mode == "Local" && current.server_mode.eq_ignore_ascii_case("Remote") {
        let root = data_root(&app)?;
        ensure_data_root(&root)?;
        let managed_running = if let Ok(mut guard) = process.0.lock() {
            if let Some(child) = guard.as_mut() {
                match child.try_wait() { Ok(None) => true, Ok(Some(_)) | Err(_) => { *guard = None; false } }
            } else { false }
        } else { return Err("无法检查本地 Bridge 状态。".into()); };
        if !managed_running {
            match bridge_port_state() {
                BridgePortState::LocalMediaManager => return Err("检测到其他 Local Media Manager Bridge 正在使用端口 47831，请先关闭它。".into()),
                BridgePortState::UnknownService => return Err("端口 47831 已被其他程序占用，无法安全切回本机服务。".into()),
                BridgePortState::Available => {
                    run_local_migration(&app, &root)?;
                    let (child, new_token) = spawn_local_bridge(&app, &root)?;
                    if let Ok(mut guard) = process.0.lock() { *guard = Some(child); } else { return Err("无法保存本地 Bridge 状态。".into()); }
                    if let Ok(mut value) = token.0.lock() { *value = new_token; } else { stop_managed_bridge(&process); return Err("无法保存本地 Bridge 会话。".into()); }
                    started_here = true;
                }
            }
        }
        if let Err(error) = wait_for_local_bridge(&process, Duration::from_secs(15)) {
            if started_here { stop_managed_bridge(&process); if let Ok(mut value) = token.0.lock() { value.clear(); } }
            return Err(error);
        }
    }
    if let Err(error) = persist_runtime(&app, &value) {
        if started_here {
            stop_managed_bridge(&process);
            if let Ok(mut value) = token.0.lock() { value.clear(); }
        }
        return Err(format!("保存运行时配置失败：{error}"));
    }
    Ok(value)
}

fn playback_settings_path(app: &AppHandle) -> PathBuf { runtime_root(app).join("client-playback.json") }

#[tauri::command]
fn get_client_playback(app: AppHandle) -> ClientPlaybackSettings {
    fs::read(playback_settings_path(&app)).ok().and_then(|bytes| serde_json::from_slice(&bytes).ok()).unwrap_or_default()
}

#[tauri::command]
fn save_client_playback(app: AppHandle, settings: ClientPlaybackSettings) -> Result<ClientPlaybackSettings, String> {
    let value = ClientPlaybackSettings { player_path: settings.player_path.trim().to_string(), use_system_default: settings.use_system_default };
    let root = runtime_root(&app); fs::create_dir_all(&root).map_err(|e| e.to_string())?;
    let path = playback_settings_path(&app); let tmp = root.join("client-playback.json.tmp");
    fs::write(&tmp, serde_json::to_vec_pretty(&value).map_err(|e| e.to_string())?).map_err(|e| e.to_string())?;
    fs::rename(&tmp, &path).map_err(|e| e.to_string())?; Ok(value)
}

#[tauri::command]
fn bridge_session_token(token: tauri::State<'_, BridgeSessionToken>) -> String {
    token.0.lock().map(|value| value.clone()).unwrap_or_default()
}

#[tauri::command]
fn close_local_media_manager(app: AppHandle) {
    app.exit(0);
}

#[tauri::command]
fn hide_main_window(app: AppHandle) -> Result<(), String> {
    if let Some(window) = app.get_webview_window("main") {
        window.hide().map_err(|error| error.to_string())?;
    }
    Ok(())
}

#[tauri::command]
fn show_main_window(app: AppHandle) -> Result<(), String> {
    if let Some(window) = app.get_webview_window("main") {
        window.show().map_err(|error| error.to_string())?;
        window.unminimize().map_err(|error| error.to_string())?;
        window.set_focus().map_err(|error| error.to_string())?;
    }
    Ok(())
}

#[tauri::command]
fn choose_directory() -> Result<Option<String>, String> {
    let script = r#"
Add-Type -AssemblyName System.Windows.Forms
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$dialog = New-Object System.Windows.Forms.FolderBrowserDialog
$dialog.ShowNewFolderButton = $true
if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
    Write-Output $dialog.SelectedPath
}
"#;
    let mut command = Command::new("powershell.exe");
    command.args(["-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-Command", script]);
    #[cfg(windows)]
    command.creation_flags(0x0800_0000);
    let output = command.output().map_err(|error| format!("文件夹选择器启动失败：{error}"))?;
    if !output.status.success() {
        let detail = String::from_utf8_lossy(&output.stderr).trim().to_string();
        return Err(if detail.is_empty() { "文件夹选择器已取消或启动失败。".to_string() } else { detail });
    }
    let selected = String::from_utf8_lossy(&output.stdout).trim().to_string();
    Ok(if selected.is_empty() { None } else { Some(selected) })
}

#[tauri::command]
fn choose_file(file_kind: Option<String>, default_directory: Option<String>) -> Result<Option<String>, String> {
    let filter = match file_kind.as_deref() {
        Some("backup") => "Local Media Manager backup (*.zip)|*.zip|All files (*.*)|*.*",
        Some("image") => "Image files|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.bmp|All files (*.*)|*.*",
        Some("video") => "Video files|*.mp4;*.mkv;*.avi;*.mov;*.wmv;*.m4v;*.ts;*.webm|All files (*.*)|*.*",
        Some("nfo") => "NFO files (*.nfo)|*.nfo|All files (*.*)|*.*",
        Some("executable") => "Applications (*.exe)|*.exe|All files (*.*)|*.*",
        Some("config") => "Configuration files|*.json;*.zip|All files (*.*)|*.*",
        _ => "All files (*.*)|*.*",
    };
    // PowerShell single-quoted strings escape apostrophes by doubling them.
    // The optional directory only controls the initial view; users can still
    // navigate to any other folder in the native picker.
    let default_directory = default_directory.unwrap_or_default().replace('\'', "''");
    let script = format!(r#"
Add-Type -AssemblyName System.Windows.Forms
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$dialog = New-Object System.Windows.Forms.OpenFileDialog
$dialog.Filter = '{filter}'
$dialog.Multiselect = $false
if ('{default_directory}' -ne '' -and (Test-Path -LiteralPath '{default_directory}' -PathType Container)) {{
    $dialog.InitialDirectory = '{default_directory}'
}}
if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {{
    Write-Output $dialog.FileName
}}
"#);
    let mut command = Command::new("powershell.exe");
    command.args(["-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-Command", &script]);
    #[cfg(windows)]
    command.creation_flags(0x0800_0000);
    let output = command.output().map_err(|error| format!("文件选择器启动失败：{error}"))?;
    if !output.status.success() {
        let detail = String::from_utf8_lossy(&output.stderr).trim().to_string();
        return Err(if detail.is_empty() { "文件选择器已取消或启动失败。".to_string() } else { detail });
    }
    let selected = String::from_utf8_lossy(&output.stdout).trim().to_string();
    Ok(if selected.is_empty() { None } else { Some(selected) })
}

fn bridge_candidates_from(app: &impl Manager<tauri::Wry>) -> Vec<PathBuf> {
    let mut candidates = Vec::new();
    if let Some(path) = std::env::var_os("LMM_BRIDGE_PATH") {
        candidates.push(PathBuf::from(path));
    }
    if let Ok(resources) = app.path().resource_dir() {
        candidates.push(resources.join("bridge").join("LocalMediaManager.Bridge.exe"));
        candidates.push(resources.join("resources").join("bridge").join("LocalMediaManager.Bridge.exe"));
    }
    candidates.push(
        PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("resources")
            .join("bridge")
            .join("LocalMediaManager.Bridge.exe"),
    );
    candidates.push(
        PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("backend")
            .join("LocalMediaManager.Bridge")
            .join("bin")
            .join("Debug")
            .join("net8.0")
            .join("LocalMediaManager.Bridge.exe"),
    );
    candidates
}

fn migration_candidates_from(app: &impl Manager<tauri::Wry>) -> Vec<PathBuf> {
    let mut candidates = Vec::new();
    if let Some(path) = std::env::var_os("LMM_MIGRATION_PATH") { candidates.push(PathBuf::from(path)); }
    if let Ok(resources) = app.path().resource_dir() {
        candidates.push(resources.join("migration").join("LocalMediaManager.Migration.exe"));
        candidates.push(resources.join("resources").join("migration").join("LocalMediaManager.Migration.exe"));
    }
    candidates.push(PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("resources").join("migration").join("LocalMediaManager.Migration.exe"));
    candidates.push(PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("..").join("backend").join("LocalMediaManager.Migration").join("bin").join("Debug").join("net8.0").join("LocalMediaManager.Migration.exe"));
    candidates
}

fn configure_release_process(command: &mut Command, log_path: &Path) -> std::io::Result<()> {
    if cfg!(debug_assertions) { return Ok(()); }
    if let Some(parent) = log_path.parent() { fs::create_dir_all(parent)?; }
    rotate_log(log_path)?;
    let output = OpenOptions::new().create(true).append(true).open(log_path)?;
    command.stdout(Stdio::from(output.try_clone()?)).stderr(Stdio::from(output));
    #[cfg(windows)]
    command.creation_flags(0x0800_0000);
    Ok(())
}

fn rotate_log(path: &Path) -> std::io::Result<()> {
    const MAX_LOG_BYTES: u64 = 5 * 1024 * 1024;
    if path.metadata().map(|metadata| metadata.len()).unwrap_or(0) < MAX_LOG_BYTES { return Ok(()); }
    let rotated = path.with_extension("log.1");
    if rotated.exists() { fs::remove_file(&rotated)?; }
    fs::rename(path, rotated)
}

#[derive(Debug, PartialEq)]
enum BridgePortState {
    Available,
    LocalMediaManager,
    UnknownService,
}

#[tauri::command]
fn choose_save_file(suggested_name: String) -> Result<Option<String>, String> {
    let safe_name = suggested_name
        .chars()
        .filter(|character| !matches!(character, '\\' | '/' | ':' | '*' | '?' | '"' | '\'' | '<' | '>' | '|'))
        .collect::<String>();
    let safe_name = if safe_name.trim().is_empty() { "export.csv".to_string() } else { safe_name };
    let script = format!(r#"
Add-Type -AssemblyName System.Windows.Forms
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$dialog = New-Object System.Windows.Forms.SaveFileDialog
$dialog.Filter = 'CSV files (*.csv)|*.csv|All files (*.*)|*.*'
$dialog.FileName = '{safe_name}'
$dialog.OverwritePrompt = $true
if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {{
    Write-Output $dialog.FileName
}}
"#);
    let mut command = Command::new("powershell.exe");
    command.args(["-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-Command", &script]);
    #[cfg(windows)]
    command.creation_flags(0x0800_0000);
    let output = command.output().map_err(|error| format!("保存位置选择器启动失败：{error}"))?;
    if !output.status.success() {
        let detail = String::from_utf8_lossy(&output.stderr).trim().to_string();
        return Err(if detail.is_empty() { "保存位置选择器已取消或启动失败。".to_string() } else { detail });
    }
    let selected = String::from_utf8_lossy(&output.stdout).trim().to_string();
    Ok(if selected.is_empty() { None } else { Some(selected) })
}

#[tauri::command]
fn write_download_file(path: String, bytes: Vec<u8>) -> Result<(), String> {
    let target = PathBuf::from(path);
    if !target.is_absolute() {
        return Err("保存位置必须是绝对路径。".to_string());
    }
    std::fs::write(target, bytes).map_err(|error| format!("保存文件失败：{error}"))
}

#[tauri::command]
fn choose_image_file() -> Result<Option<String>, String> {
    let script = r#"
Add-Type -AssemblyName System.Windows.Forms
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$dialog = New-Object System.Windows.Forms.OpenFileDialog
$dialog.Filter = 'Images (*.jpg;*.jpeg;*.png;*.webp;*.gif)|*.jpg;*.jpeg;*.png;*.webp;*.gif'
$dialog.Multiselect = $false
if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { Write-Output $dialog.FileName }
"#;
    let mut command = Command::new("powershell.exe"); command.args(["-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-Command", script]);
    #[cfg(windows)] command.creation_flags(0x0800_0000);
    let output = command.output().map_err(|e| format!("图片选择器启动失败：{e}"))?;
    if !output.status.success() { return Err(String::from_utf8_lossy(&output.stderr).trim().to_string()); }
    let selected = String::from_utf8_lossy(&output.stdout).trim().to_string(); Ok((!selected.is_empty()).then_some(selected))
}

#[tauri::command]
fn read_image_file(path: String) -> Result<Vec<u8>, String> {
    let path = PathBuf::from(path);
    let extension = path.extension().and_then(|value| value.to_str()).unwrap_or("").to_ascii_lowercase();
    if !matches!(extension.as_str(), "jpg" | "jpeg" | "png" | "webp" | "gif") { return Err("不支持的图片扩展名。".into()); }
    let metadata = fs::metadata(&path).map_err(|e| e.to_string())?;
    if metadata.len() > 64 * 1024 * 1024 { return Err("图片超过 64 MB 安全限制。".into()); }
    fs::read(path).map_err(|e| e.to_string())
}

#[tauri::command]
fn open_directory_local(path: String) -> Result<String, String> {
    #[cfg(windows)]
    {
        let value = path.trim();
        if value.is_empty() { return Err("目录路径为空。".into()); }
        let directory = PathBuf::from(value);
        if !directory.is_absolute() { return Err("目录路径必须是绝对路径。".into()); }
        if !directory.is_dir() { return Err("目录不存在或不可访问。".into()); }
        Command::new("explorer.exe").arg(directory.as_os_str()).spawn().map_err(|_| "无法启动 Windows 文件资源管理器。".to_string())?;
        return Ok("已打开目录。".into());
    }
    #[cfg(not(windows))]
    { let _ = path; Err("当前平台不支持打开本地目录。".into()) }
}

#[tauri::command]
fn reveal_file_local(path: String) -> Result<String, String> {
    #[cfg(windows)]
    {
        let value = path.trim();
        if value.is_empty() { return Err("文件路径为空。".into()); }
        let file = PathBuf::from(value);
        if !file.is_absolute() { return Err("文件路径必须是绝对路径。".into()); }
        if !file.is_file() { return Err("文件不存在或不可访问。".into()); }
        let argument = format!("/select,{}", file.display());
        Command::new("explorer.exe").arg(argument).spawn().map_err(|_| "无法启动 Windows 文件资源管理器。".to_string())?;
        return Ok("已定位文件。".into());
    }
    #[cfg(not(windows))]
    { let _ = path; Err("当前平台不支持定位本地文件。".into()) }
}

#[tauri::command]
fn open_url_local(url: String) -> Result<String, String> {
    #[cfg(windows)]
    {
        let value = url.trim();
        let Some((scheme, remainder)) = value.split_once("://") else { return Err("仅支持有效的 HTTP 或 HTTPS 网址。".into()); };
        if !matches!(scheme.to_ascii_lowercase().as_str(), "http" | "https")
            || remainder.is_empty()
            || remainder.chars().any(|character| character.is_whitespace() || character.is_control())
            || remainder.split(['/', '?', '#']).next().is_none_or(|host| host.is_empty())
        { return Err("仅支持有效的 HTTP 或 HTTPS 网址。".into()); }
        Command::new("cmd").args(["/C", "start", "", value]).spawn().map_err(|_| "无法使用系统默认程序打开网址。".to_string())?;
        return Ok("已用系统默认程序打开网址。".into());
    }
    #[cfg(not(windows))]
    { let _ = url; Err("当前平台不支持打开本地网址。".into()) }
}

#[tauri::command]
fn open_media(player_path: String, source: String, extension: String, remote: bool) -> Result<(), String> {
    #[cfg(windows)]
    {
        if remote && !(source.starts_with("http://") || source.starts_with("https://")) { return Err("远程播放地址无效。".into()); }
        if !remote && !Path::new(&source).is_file() { return Err("本地视频文件不存在。".into()); }
        let (path, arguments) = if !player_path.trim().is_empty() {
            let path = PathBuf::from(player_path.trim());
            let arguments = if default_player_for_extension(&extension).is_some_and(|associated| {
                associated.to_string_lossy().eq_ignore_ascii_case(&path.to_string_lossy())
            }) { default_player_arguments(&extension, &source, remote) } else { vec![source.clone()] };
            (path, arguments)
        } else {
            match default_player_for_extension(&extension) {
                Some(path) => (path, default_player_arguments(&extension, &source, remote)),
                None => {
                    use windows_sys::Win32::UI::Shell::{SHOpenWithDialog, OPENASINFO, OAIF_ALLOW_REGISTRATION};
                    let chooser_file = format!("LMM playback{}", extension);
                    let chooser_wide: Vec<u16> = chooser_file.encode_utf16().chain(std::iter::once(0)).collect();
                    let info = OPENASINFO { pcszFile: chooser_wide.as_ptr(), pcszClass: std::ptr::null(), oaifInFlags: OAIF_ALLOW_REGISTRATION };
                    let result = unsafe { SHOpenWithDialog(std::ptr::null_mut(), &info) };
                    if result < 0 { return Err(format!("Windows 选择应用界面启动失败：HRESULT 0x{:08X}", result as u32)); }
                    return Ok(())
                }
            }
        };
        let exists = path.is_file();
        if std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1") {
            let safe_source = if remote { format!("{}?ticket=REDACTED", source.split('?').next().unwrap_or(&source)) } else { source.clone() };
            eprintln!("PlaybackSourceType={} PlayerPath={} PlayerExists={} LaunchAttempt=true Source={}", if remote { "HttpStream" } else { "LocalFile" }, path.display(), exists, safe_source);
        }
        if !exists { return Err("配置的外部播放器不存在。".into()); }
        let child = Command::new(path).args(&arguments).spawn().map_err(|e| format!("外部播放器启动失败：{e}"))?;
        if std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1") {
            eprintln!("LaunchResult=success PlayerPID={}", child.id());
        }
        Ok(())
    }
    #[cfg(not(windows))]
    { let _ = (source, extension, remote); Err("PlatformNotSupported: Windows 外部播放器仅支持 Windows Desktop。".into()) }
}

#[cfg(windows)]
fn default_player_for_extension(extension: &str) -> Option<PathBuf> {
    use windows_sys::Win32::UI::Shell::{AssocQueryStringW, ASSOCF_NONE, ASSOCSTR_EXECUTABLE};
    let ext = if extension.starts_with('.') { extension.to_ascii_lowercase() } else { format!(".{extension}").to_ascii_lowercase() };
    let wide: Vec<u16> = ext.encode_utf16().chain(std::iter::once(0)).collect();
    let mut chars = 0u32;
    let hr = unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_EXECUTABLE, wide.as_ptr(), std::ptr::null(), std::ptr::null_mut(), &mut chars) };
    if chars == 0 || (hr < 0 && hr != 0x8007007a_u32 as i32) { return None; }
    let mut buffer = vec![0u16; chars as usize + 1];
    let mut capacity = buffer.len() as u32;
    let hr = unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_EXECUTABLE, wide.as_ptr(), std::ptr::null(), buffer.as_mut_ptr(), &mut capacity) };
    if hr < 0 { return None; }
    let end = buffer.iter().position(|value| *value == 0).unwrap_or(buffer.len());
    let path = PathBuf::from(String::from_utf16_lossy(&buffer[..end]));
    path.is_file().then_some(path)
}

#[cfg(windows)]
fn default_player_arguments(extension: &str, source: &str, remote: bool) -> Vec<String> {
    use windows_sys::Win32::Foundation::LocalFree;
    use windows_sys::Win32::UI::Shell::{AssocQueryStringW, CommandLineToArgvW, ASSOCF_NONE, ASSOCSTR_COMMAND};

    let ext = if extension.starts_with('.') { extension.to_ascii_lowercase() } else { format!(".{extension}").to_ascii_lowercase() };
    let wide: Vec<u16> = ext.encode_utf16().chain(std::iter::once(0)).collect();
    let mut chars = 0u32;
    let hr = unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_COMMAND, wide.as_ptr(), std::ptr::null(), std::ptr::null_mut(), &mut chars) };
    if chars == 0 || (hr < 0 && hr != 0x8007007a_u32 as i32) { return vec![source.to_string()]; }
    let mut command = vec![0u16; chars as usize + 1];
    let mut capacity = command.len() as u32;
    if unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_COMMAND, wide.as_ptr(), std::ptr::null(), command.as_mut_ptr(), &mut capacity) } < 0 {
        return vec![source.to_string()];
    }
    let mut argc = 0i32;
    let argv = unsafe { CommandLineToArgvW(command.as_ptr(), &mut argc) };
    if argv.is_null() || argc < 1 { return vec![source.to_string()]; }
    let parts: Vec<String> = unsafe { std::slice::from_raw_parts(argv, argc as usize) }.iter().map(|value| {
        let mut len = 0usize;
        while unsafe { *value.add(len) } != 0 { len += 1; }
        String::from_utf16_lossy(unsafe { std::slice::from_raw_parts(*value, len) })
    }).collect();
    let _ = unsafe { LocalFree(argv.cast()) };
    expand_player_arguments(&parts[1..], source, remote)
}

#[cfg(windows)]
fn expand_player_arguments(template: &[String], source: &str, remote: bool) -> Vec<String> {
    let mut inserted = false;
    let mut arguments: Vec<String> = template.iter().filter_map(|argument| {
        if argument == "%*" { return None; }
        let replacement = argument.replace("%1", source).replace("%L", source).replace("%l", source);
        if replacement != *argument { inserted = true; }
        Some(replacement)
    }).collect();
    if !inserted { arguments.push(source.to_string()); }
    if remote {
        // Some file associations append local-file origin markers to the open verb.
        // They must not accompany a signed HTTP playback URL.
        let mut index = 0;
        while index + 1 < arguments.len() {
            let local_origin = (arguments[index].eq_ignore_ascii_case("/sopenfrom")
                && arguments[index + 1].eq_ignore_ascii_case("WndExplr"))
                || (arguments[index].eq_ignore_ascii_case("/sstartfrom")
                    && arguments[index + 1].eq_ignore_ascii_case("LocalFile"));
            if local_origin { arguments.drain(index..index + 2); }
            else { index += 1; }
        }
    }
    arguments
}

fn bridge_port_state() -> BridgePortState {
    let address = SocketAddr::from(([127, 0, 0, 1], 47831));
    let Ok(mut stream) = TcpStream::connect_timeout(&address, Duration::from_millis(250)) else {
        return BridgePortState::Available;
    };
    let _ = stream.set_read_timeout(Some(Duration::from_millis(500)));
    let _ = stream.set_write_timeout(Some(Duration::from_millis(500)));
    if stream.write_all(b"GET /health HTTP/1.1\r\nHost: 127.0.0.1:47831\r\nConnection: close\r\n\r\n").is_err() {
        return BridgePortState::UnknownService;
    }

    let mut response = Vec::with_capacity(4096);
    let mut chunk = [0u8; 2048];
    while response.len() < 16 * 1024 {
        match stream.read(&mut chunk) {
            Ok(0) => break,
            Ok(read) => response.extend_from_slice(&chunk[..read]),
            Err(_) => break,
        }
    }
    if is_local_media_manager_health(&response) { BridgePortState::LocalMediaManager } else { BridgePortState::UnknownService }
}

fn is_local_media_manager_health(response: &[u8]) -> bool {
    let text = String::from_utf8_lossy(response);
    text.starts_with("HTTP/1.1 200")
        && text.contains("\"product\":\"Local Media Manager\"")
        && text.contains("\"status\":\"ok\"")
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    let app = tauri::Builder::default()
        .invoke_handler(tauri::generate_handler![bridge_session_token, get_client_runtime, save_client_runtime, get_client_playback, save_client_playback, close_local_media_manager, hide_main_window, show_main_window, open_media, choose_directory, choose_file, choose_save_file, write_download_file, choose_image_file, read_image_file, open_directory_local, reveal_file_local, open_url_local])
        .setup(|app| {
            let _ = clear_remote_auth_secrets(app.handle());
            let test_mode = std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1");
            if test_mode {
                if let Some(window) = app.get_webview_window("main") {
                    let _ = window.set_title("Local Media Manager [Docker Test]");
                }
            }
            app.manage(BridgeProcess(Mutex::new(None)));
            app.manage(BridgeSessionToken(Mutex::new(String::new())));
            app.manage(BridgeLifecycle(Mutex::new(())));
            // A configured remote Server owns its own workers and database. In that mode
            // the desktop shell must not start the bundled Bridge or Migration process.
            let runtime = read_runtime(&app.handle());
            let remote = runtime.server_mode.eq_ignore_ascii_case("Remote") || std::env::var("LMM_REMOTE_SERVER_URL").ok().filter(|value| !value.trim().is_empty()).is_some();
            if remote {
                println!("ClientRuntime mode=Remote ServerUrl={}", runtime.server_url);
                return Ok(());
            }
            match bridge_port_state() {
                BridgePortState::Available => {}
                BridgePortState::LocalMediaManager => return Err("检测到另一个 Local Media Manager Bridge 正在使用端口 47831。请先退出已有程序或结束残留进程。".into()),
                BridgePortState::UnknownService => return Err("端口 47831 已被其他程序占用，Local Media Manager 无法安全启动。".into()),
            }
            let process = app.state::<BridgeProcess>();
            let token_state = app.state::<BridgeSessionToken>();
            let data_root = match data_root(&app.handle()) { Ok(root) => root, Err(error) => return Err(error.into()) };
            if let Err(error) = ensure_data_root(&data_root) { return Err(error.into()); }
            if let Err(error) = run_local_migration(&app.handle(), &data_root) { return Err(error.into()); }
            let (child, token) = match spawn_local_bridge(&app.handle(), &data_root) { Ok(value) => value, Err(error) => return Err(error.into()) };
            *process.0.lock().map_err(|_| "无法保存本地 Bridge 状态。")? = Some(child);
            *token_state.0.lock().map_err(|_| "无法保存本地 Bridge 会话。")? = token;
            let show = MenuItem::with_id(app, "show", "显示主窗口", true, None::<&str>)?;
            let hide = MenuItem::with_id(app, "hide", "隐藏主窗口", true, None::<&str>)?;
            let quit = MenuItem::with_id(app, "quit", "退出", true, None::<&str>)?;
            let menu = Menu::with_items(app, &[&show, &hide, &quit])?;
            let tray = TrayIconBuilder::new()
                .tooltip("Local Media Manager")
                .menu(&menu)
                .show_menu_on_left_click(false)
                .on_menu_event(|app, event| match event.id.as_ref() {
                    "show" => { let _ = show_main_window(app.clone()); }
                    "hide" => { let _ = hide_main_window(app.clone()); }
                    "quit" => { let _ = app.emit("lmm-tray-quit", ()); }
                    _ => {}
                })
                .on_tray_icon_event(|tray, event| {
                    if let TrayIconEvent::Click { button: MouseButton::Left, button_state: MouseButtonState::Up, .. } = event {
                        let _ = show_main_window(tray.app_handle().clone());
                    }
                });
            if let Some(icon) = app.default_window_icon() {
                tray.icon(icon.clone()).build(app)?;
            } else {
                tray.build(app)?;
            }
            Ok(())
        })
        .build(tauri::generate_context!())
        .expect("failed to build Local Media Manager");

    app.run(|handle, event| {
        if matches!(event, RunEvent::Exit | RunEvent::ExitRequested { .. }) {
            if let Some(process) = handle.try_state::<BridgeProcess>() {
                if let Ok(mut child) = process.0.lock() {
                    if let Some(mut running) = child.take() {
                        let _ = running.kill();
                        let _ = running.wait();
                    }
                }
            }
        }
    });
}

#[cfg(test)]
mod tests {
    use super::{is_local_media_manager_health, rotate_log};
    #[cfg(windows)]
    use super::expand_player_arguments;
    use std::{fs::{self, OpenOptions}, path::PathBuf};
    use uuid::Uuid;

    #[test]
    fn oversized_release_log_is_rotated_without_deleting_evidence() {
        let root: PathBuf = std::env::temp_dir().join(format!("lmm-log-test-{}", Uuid::new_v4()));
        fs::create_dir_all(&root).unwrap();
        let log = root.join("bridge.log");
        let file = OpenOptions::new().create(true).write(true).open(&log).unwrap();
        file.set_len(5 * 1024 * 1024 + 1).unwrap();

        rotate_log(&log).unwrap();

        assert!(!log.exists());
        assert!(root.join("bridge.log.1").exists());
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn health_probe_accepts_only_local_media_manager_identity() {
        assert!(is_local_media_manager_health(b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n\r\n{\"product\":\"Local Media Manager\",\"status\":\"ok\"}"));
        assert!(!is_local_media_manager_health(b"HTTP/1.1 200 OK\r\n\r\n{\"product\":\"Other Service\",\"status\":\"ok\"}"));
        assert!(!is_local_media_manager_health(b"HTTP/1.1 503 Service Unavailable\r\n\r\n{\"product\":\"Local Media Manager\",\"status\":\"ok\"}"));
    }

    #[cfg(windows)]
    #[test]
    fn associated_player_command_keeps_local_arguments_but_drops_local_origin_for_remote_urls() {
        let url = "https://192.168.3.17:47931/api/videos/1/stream?ticket=example";
        let template = ["/play", "%1", "/sopenfrom", "WndExplr", "/sstartfrom", "LocalFile"]
            .map(str::to_string);
        assert_eq!(expand_player_arguments(&template, url, true), ["/play", url]);
        let file = "C:\\media\\probe.mp4";
        assert_eq!(expand_player_arguments(&template, file, false), [
            "/play", file, "/sopenfrom", "WndExplr", "/sstartfrom", "LocalFile",
        ]);
    }
}
