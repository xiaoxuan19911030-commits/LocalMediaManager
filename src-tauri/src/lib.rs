use std::{
    collections::HashSet,
    ffi::OsString,
    fs::{self, OpenOptions},
    io::{Read, Write},
    net::{SocketAddr, TcpStream},
    path::{Path, PathBuf},
    process::{Child, Command, Stdio},
    sync::Mutex,
    thread,
    time::{Duration, Instant},
};
use serde::{Deserialize, Serialize};
use tauri::{
    AppHandle, Emitter, Manager, RunEvent,
    ipc::{InvokeBody, Request, Response},
    menu::{Menu, MenuItem},
    tray::{MouseButton, MouseButtonState, TrayIconBuilder, TrayIconEvent},
};
use uuid::Uuid;

#[cfg(windows)]
use std::os::windows::io::AsRawHandle;
#[cfg(windows)]
use std::os::windows::process::CommandExt;

mod playback_relay;

struct BridgeProcess(Mutex<Option<Child>>);
struct BridgeSessionToken(Mutex<String>);
struct BridgeLifecycle(Mutex<()>);

struct BridgeJobObject {
    #[cfg(windows)]
    raw_handle: Mutex<Option<isize>>,
    #[cfg(not(windows))]
    _marker: (),
}

impl BridgeJobObject {
    fn create() -> Self {
        #[cfg(windows)]
        {
            use windows_sys::Win32::System::JobObjects::{
                CreateJobObjectW, JOBOBJECT_EXTENDED_LIMIT_INFORMATION,
                JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, JobObjectExtendedLimitInformation,
                SetInformationJobObject,
            };
            unsafe {
                let job = CreateJobObjectW(std::ptr::null(), std::ptr::null());
                if job.is_null() {
                    return Self { raw_handle: Mutex::new(None) };
                }
                let mut info: JOBOBJECT_EXTENDED_LIMIT_INFORMATION = std::mem::zeroed();
                info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                let ok = SetInformationJobObject(
                    job,
                    JobObjectExtendedLimitInformation,
                    &info as *const _ as *const _,
                    std::mem::size_of::<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>() as u32,
                );
                if ok == 0 {
                    windows_sys::Win32::Foundation::CloseHandle(job);
                    return Self { raw_handle: Mutex::new(None) };
                }
                Self { raw_handle: Mutex::new(Some(job as isize)) }
            }
        }
        #[cfg(not(windows))]
        {
            Self { _marker: () }
        }
    }

    fn assign(&self, child: &Child) {
        #[cfg(windows)]
        {
            use windows_sys::Win32::Foundation::HANDLE;
            use windows_sys::Win32::System::JobObjects::AssignProcessToJobObject;
            let guard = self.raw_handle.lock().unwrap_or_else(|p| p.into_inner());
            if let Some(raw) = *guard {
                unsafe {
                    let _ = AssignProcessToJobObject(raw as HANDLE, child.as_raw_handle() as HANDLE);
                }
            }
        }
        #[cfg(not(windows))]
        let _ = child;
    }
}

impl Drop for BridgeJobObject {
    fn drop(&mut self) {
        #[cfg(windows)]
        {
            use windows_sys::Win32::Foundation::{CloseHandle, HANDLE};
            let mut guard = self.raw_handle.lock().unwrap_or_else(|p| p.into_inner());
            if let Some(raw) = guard.take() {
                unsafe {
                    let _ = CloseHandle(raw as HANDLE);
                }
            }
        }
    }
}

#[derive(Default)]
struct ApprovedDialogPaths {
    read: Mutex<HashSet<String>>,
    write: Mutex<HashSet<String>>,
}

impl ApprovedDialogPaths {
    fn approve_read(&self, path: &Path) {
        self.read.lock().unwrap_or_else(|p| p.into_inner()).insert(normalize_dialog_path_key(path));
    }

    fn approve_write(&self, path: &Path) {
        self.write.lock().unwrap_or_else(|p| p.into_inner()).insert(normalize_dialog_path_key(path));
    }

    fn is_read_approved(&self, path: &Path) -> bool {
        self.read.lock().unwrap_or_else(|p| p.into_inner()).contains(&normalize_dialog_path_key(path))
    }

    fn is_write_approved(&self, path: &Path) -> bool {
        self.write.lock().unwrap_or_else(|p| p.into_inner()).contains(&normalize_dialog_path_key(path))
    }
}

fn normalize_dialog_path_key(path: &Path) -> String {
    let raw = path.to_string_lossy().replace('/', "\\");
    let stripped = raw.strip_prefix("\\\\?\\").unwrap_or(&raw);
    let trimmed = if stripped.len() > 3 {
        stripped.trim_end_matches('\\')
    } else {
        stripped
    };
    if cfg!(windows) {
        trimmed.to_ascii_lowercase()
    } else {
        trimmed.to_string()
    }
}

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct ClientRuntimeSettings {
    server_mode: String,
    server_url: String,
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq)]
#[serde(rename_all = "camelCase")]
struct MainWindowState {
    width: f64,
    height: f64,
    x: Option<f64>,
    y: Option<f64>,
    maximized: bool,
}

struct MainWindowGeometry(Mutex<Option<MainWindowState>>);

fn window_state_path(app: &AppHandle) -> PathBuf {
    runtime_root(app).join("main-window-state.json")
}

fn read_main_window_state(app: &AppHandle) -> Option<MainWindowState> {
    let bytes = fs::read(window_state_path(app)).ok()?;
    let state: MainWindowState = serde_json::from_slice(&bytes).ok()?;
    if !state.width.is_finite() || !state.height.is_finite() || state.width < 400.0 || state.height < 300.0 {
        return None;
    }
    Some(state)
}

fn persist_main_window_state(app: &AppHandle, state: &MainWindowState) -> Result<(), String> {
    if !state.width.is_finite() || !state.height.is_finite() || state.width < 400.0 || state.height < 300.0 {
        return Ok(());
    }
    let root = runtime_root(app);
    fs::create_dir_all(&root).map_err(|e| e.to_string())?;
    let path = window_state_path(app);
    let tmp = root.join("main-window-state.json.tmp");
    let bytes = serde_json::to_vec_pretty(state).map_err(|e| e.to_string())?;
    fs::write(&tmp, bytes).map_err(|e| e.to_string())?;
    fs::rename(&tmp, &path).map_err(|e| e.to_string())
}

fn compute_default_window_size(work_w: f64, work_h: f64) -> (f64, f64) {
    let safe_w = if work_w.is_finite() && work_w > 0.0 { work_w } else { 1200.0 };
    let safe_h = if work_h.is_finite() && work_h > 0.0 { work_h } else { 760.0 };
    let max_w = (safe_w * 0.94).max(640.0);
    let max_h = (safe_h * 0.92).max(480.0);
    let min_w = 900.0_f64.min(max_w);
    let min_h = 600.0_f64.min(max_h);
    let width = (safe_w * 0.84).clamp(min_w, 1520.0_f64.min(max_w)).round();
    let height = (safe_h * 0.86).clamp(min_h, 940.0_f64.min(max_h)).round();
    (width, height)
}

fn clamp_window_state_to_monitors(
    saved: &MainWindowState,
    monitors: &[(f64, f64, f64, f64)],
) -> MainWindowState {
    if monitors.is_empty() {
        return MainWindowState {
            width: saved.width.max(900.0).round(),
            height: saved.height.max(600.0).round(),
            x: saved.x,
            y: saved.y,
            maximized: saved.maximized,
        };
    }

    let target = match (saved.x, saved.y) {
        (Some(sx), Some(sy)) if sx.is_finite() && sy.is_finite() => {
            let cx = sx + saved.width / 2.0;
            let cy = sy + saved.height / 2.0;
            monitors
                .iter()
                .copied()
                .find(|&(mx, my, mw, mh)| cx >= mx && cx <= mx + mw && cy >= my && cy <= my + mh)
                .or_else(|| {
                    monitors
                        .iter()
                        .copied()
                        .max_by(|a, b| {
                            let area = |m: (f64, f64, f64, f64)| -> f64 {
                                let ix = (sx + saved.width).min(m.0 + m.2) - sx.max(m.0);
                                let iy = (sy + saved.height).min(m.1 + m.3) - sy.max(m.1);
                                if ix > 0.0 && iy > 0.0 { ix * iy } else { 0.0 }
                            };
                            area(*a).total_cmp(&area(*b))
                        })
                })
                .unwrap_or(monitors[0])
        }
        _ => monitors[0],
    };

    let (mx, my, mw, mh) = target;
    let max_w = (mw * 0.98).max(640.0);
    let max_h = (mh * 0.98).max(480.0);
    let min_w = 900.0_f64.min(mw * 0.96).max(640.0_f64.min(max_w));
    let min_h = 600.0_f64.min(mh * 0.96).max(480.0_f64.min(max_h));
    let width = saved.width.clamp(min_w, max_w).round();
    let height = saved.height.clamp(min_h, max_h).round();
    let (x, y) = match (saved.x, saved.y) {
        (Some(sx), Some(sy)) if sx.is_finite() && sy.is_finite() => (
            Some(sx.clamp(mx, (mx + mw - width).max(mx)).round()),
            Some(sy.clamp(my, (my + mh - height).max(my)).round()),
        ),
        _ => (None, None),
    };

    MainWindowState {
        width,
        height,
        x,
        y,
        maximized: saved.maximized,
    }
}

fn collect_monitor_work_areas(window: &tauri::WebviewWindow) -> Vec<(f64, f64, f64, f64)> {
    let mut areas = Vec::new();
    let to_logical = |monitor: &tauri::Monitor| -> Option<(f64, f64, f64, f64)> {
        let scale = monitor.scale_factor();
        if !scale.is_finite() || scale <= 0.0 {
            return None;
        }
        let work = monitor.work_area();
        Some((
            work.position.x as f64 / scale,
            work.position.y as f64 / scale,
            work.size.width as f64 / scale,
            work.size.height as f64 / scale,
        ))
    };
    if let Ok(Some(primary)) = window.primary_monitor() {
        if let Some(area) = to_logical(&primary) {
            areas.push(area);
        }
    }
    if let Ok(available) = window.available_monitors() {
        for monitor in available {
            if let Some(area) = to_logical(&monitor) {
                if !areas.iter().any(|existing| {
                    (existing.0 - area.0).abs() < 1.0
                        && (existing.1 - area.1).abs() < 1.0
                        && (existing.2 - area.2).abs() < 1.0
                        && (existing.3 - area.3).abs() < 1.0
                }) {
                    areas.push(area);
                }
            }
        }
    }
    areas
}

fn flush_main_window_state(app: &AppHandle) {
    if let Some(geometry) = app.try_state::<MainWindowGeometry>() {
        let snapshot = geometry.0.lock().unwrap_or_else(|p| p.into_inner()).clone();
        if let Some(state) = snapshot {
            let _ = persist_main_window_state(app, &state);
        }
    }
}

fn restore_and_track_main_window(app: &tauri::App, test_mode: bool) {
    let Some(window) = app.get_webview_window("main") else {
        return;
    };
    let monitors = collect_monitor_work_areas(&window);
    let initial_state = if let Some(saved) = read_main_window_state(app.handle()) {
        let clamped = clamp_window_state_to_monitors(&saved, &monitors);
        let _ = window.set_size(tauri::LogicalSize::new(clamped.width, clamped.height));
        match (clamped.x, clamped.y) {
            (Some(x), Some(y)) => {
                let _ = window.set_position(tauri::LogicalPosition::new(x, y));
            }
            _ => {
                let _ = window.center();
            }
        }
        if clamped.maximized && !test_mode {
            let _ = window.maximize();
        }
        Some(clamped)
    } else if let Some(&(_, _, work_w, work_h)) = monitors.first() {
        let (width, height) = compute_default_window_size(work_w, work_h);
        let _ = window.set_size(tauri::LogicalSize::new(width, height));
        let _ = window.center();
        Some(MainWindowState {
            width,
            height,
            x: None,
            y: None,
            maximized: false,
        })
    } else {
        None
    };

    if let Some(geometry) = app.try_state::<MainWindowGeometry>() {
        *geometry.0.lock().unwrap_or_else(|p| p.into_inner()) = initial_state;
    }

    let app_handle = app.handle().clone();
    let tracked_window = window.clone();
    window.on_window_event(move |event| match event {
        tauri::WindowEvent::Resized(_) | tauri::WindowEvent::Moved(_) => {
            if tracked_window.is_minimized().unwrap_or(false) {
                return;
            }
            let maximized = tracked_window.is_maximized().unwrap_or(false);
            let scale = tracked_window.scale_factor().unwrap_or(1.0);
            if !scale.is_finite() || scale <= 0.0 {
                return;
            }
            if let Some(geometry) = app_handle.try_state::<MainWindowGeometry>() {
                let mut guard = geometry.0.lock().unwrap_or_else(|p| p.into_inner());
                if maximized {
                    if let Some(state) = guard.as_mut() {
                        state.maximized = true;
                    }
                    return;
                }
                if let Ok(size) = tracked_window.inner_size() {
                    let width = (size.width as f64 / scale).round();
                    let height = (size.height as f64 / scale).round();
                    if width >= 400.0 && height >= 300.0 {
                        let (x, y) = match tracked_window.outer_position() {
                            Ok(pos) => (
                                Some((pos.x as f64 / scale).round()),
                                Some((pos.y as f64 / scale).round()),
                            ),
                            Err(_) => (
                                guard.as_ref().and_then(|s| s.x),
                                guard.as_ref().and_then(|s| s.y),
                            ),
                        };
                        *guard = Some(MainWindowState {
                            width,
                            height,
                            x,
                            y,
                            maximized: false,
                        });
                    }
                }
            }
        }
        tauri::WindowEvent::CloseRequested { .. } | tauri::WindowEvent::Destroyed => {
            flush_main_window_state(&app_handle);
        }
        _ => {}
    });
}

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
struct ClientPlaybackSettings {
    player_path: String,
    use_system_default: bool,
}

impl Default for ClientPlaybackSettings {
    fn default() -> Self {
        Self { player_path: String::new(), use_system_default: true }
    }
}

impl Default for ClientRuntimeSettings {
    fn default() -> Self {
        Self { server_mode: "Local".into(), server_url: "http://127.0.0.1:47831".into() }
    }
}

fn runtime_root(app: &AppHandle) -> PathBuf {
    std::env::var_os("LMM_RUNTIME_ROOT")
        .map(PathBuf::from)
        .unwrap_or_else(|| app.path().app_config_dir().unwrap_or_else(|_| PathBuf::from("runtime")).join("runtime"))
}

fn read_runtime(app: &AppHandle) -> ClientRuntimeSettings {
    if let Some(env_url) = std::env::var("LMM_REMOTE_SERVER_URL").ok().map(|v| v.trim().trim_end_matches('/').to_string()).filter(|v| !v.is_empty()) {
        return ClientRuntimeSettings {
            server_mode: "Remote".into(),
            server_url: env_url,
        };
    }
    let path = runtime_root(app).join("client-runtime.json");
    let Ok(bytes) = fs::read(&path) else { return ClientRuntimeSettings::default() };
    serde_json::from_slice(&bytes).unwrap_or_default()
}

fn remote_secrets_path(app: &AppHandle) -> PathBuf {
    runtime_root(app).join("remote-device-secrets.dpapi")
}

fn clear_remote_auth_secrets(app: &AppHandle) -> Result<(), String> {
    let path = remote_secrets_path(app);
    match fs::remove_file(path) {
        Ok(()) => Ok(()),
        Err(error) if error.kind() == std::io::ErrorKind::NotFound => Ok(()),
        Err(error) => Err(error.to_string()),
    }
}

#[tauri::command]
fn get_client_runtime(app: AppHandle) -> ClientRuntimeSettings {
    read_runtime(&app)
}

fn persist_runtime(app: &AppHandle, value: &ClientRuntimeSettings) -> Result<(), String> {
    let root = runtime_root(app);
    fs::create_dir_all(&root).map_err(|e| e.to_string())?;
    let path = root.join("client-runtime.json");
    let tmp = root.join("client-runtime.json.tmp");
    let bytes = serde_json::to_vec_pretty(value).map_err(|e| e.to_string())?;
    fs::write(&tmp, bytes).map_err(|e| e.to_string())?;
    fs::rename(&tmp, &path).map_err(|e| e.to_string())
}

fn normalized_runtime(settings: ClientRuntimeSettings) -> Result<ClientRuntimeSettings, String> {
    let mode = if settings.server_mode.eq_ignore_ascii_case("Remote") { "Remote" } else { "Local" };
    let url = settings.server_url.trim().trim_end_matches('/').to_string();
    if mode == "Remote" && !(url.starts_with("http://") || url.starts_with("https://")) {
        return Err("Remote Server URL 必须使用 http 或 https。".into());
    }
    Ok(ClientRuntimeSettings {
        server_mode: mode.into(),
        server_url: if mode == "Local" { "http://127.0.0.1:47831".into() } else { url },
    })
}

fn data_root(app: &AppHandle) -> Result<PathBuf, String> {
    if let Some(value) = std::env::var_os("LMM_DATA_ROOT") {
        let value = PathBuf::from(value);
        if !value.as_os_str().is_empty() {
            return Ok(value);
        }
    }
    app.path()
        .app_local_data_dir()
        .map(|path| path.join("数据"))
        .map_err(|error| format!("无法确定本地数据目录：{error}"))
}

fn ensure_data_root(root: &Path) -> Result<(), String> {
    for child in ["data", "config", "logs", "MediaStorage"] {
        fs::create_dir_all(root.join(child))
            .map_err(|error| format!("无法创建本地数据目录 {}：{error}", root.join(child).display()))?;
    }
    Ok(())
}

fn log_root(app: &AppHandle) -> PathBuf {
    std::env::var_os("LMM_LOG_ROOT").map(PathBuf::from).unwrap_or_else(|| {
        app.path()
            .app_local_data_dir()
            .map(|path| path.join("logs"))
            .unwrap_or_else(|_| PathBuf::from("logs"))
    })
}

fn migration_args_for_data_root(root: &Path) -> &'static [&'static str] {
    let db = root.join("data").join("LocalMediaManager.db");
    let has_existing_db = db.is_file()
        && fs::metadata(&db).map(|meta| meta.len() > 0).unwrap_or(false);
    if has_existing_db {
        &["upgrade", "--confirm", "--skip-backup-when-up-to-date"]
    } else {
        &["init"]
    }
}

fn bridge_migration_args(root: &Path) -> Vec<&'static str> {
    let mut args = vec!["--migration"];
    args.extend_from_slice(migration_args_for_data_root(root));
    args
}

fn run_local_migration(app: &AppHandle, root: &Path) -> Result<(), String> {
    let args = migration_args_for_data_root(root);
    let is_init = args == ["init"];
    let explicit_migration = std::env::var_os("LMM_MIGRATION_PATH")
        .map(PathBuf::from)
        .filter(|path| path.is_file());
    let mut command = if let Some(path) = explicit_migration {
        let mut cmd = Command::new(path);
        cmd.args(args);
        cmd
    } else if let Some(bridge_path) = bridge_candidates_from(app).into_iter().find(|path| path.is_file()) {
        let mut cmd = Command::new(bridge_path);
        cmd.args(bridge_migration_args(root));
        cmd
    } else if let Some(mig_path) = migration_candidates_from(app).into_iter().find(|path| path.is_file()) {
        let mut cmd = Command::new(mig_path);
        cmd.args(args);
        cmd
    } else {
        if is_init {
            return Err("数据库初始化失败：未找到 LocalMediaManager.Bridge.exe。".into());
        }
        return Ok(());
    };
    command.env("LMM_NEXT_DATA_ROOT", root);
    command.env("LMM_DATA_ROOT", root);
    command.env("LMM_LEGACY_ROOT", root);
    let label = if is_init { "数据库初始化" } else { "数据库升级" };
    configure_release_process(&mut command, &log_root(app).join("migration.log"))
        .map_err(|error| format!("{label}日志初始化失败：{error}"))?;
    let status = command.status().map_err(|error| format!("{label}启动失败：{error}"))?;
    if !status.success() {
        return Err(format!("{label}失败：{status}"));
    }
    Ok(())
}

fn spawn_local_bridge(app: &AppHandle, root: &Path) -> Result<(Child, String), String> {
    let token = Uuid::new_v4().simple().to_string();
    let path = bridge_candidates_from(app)
        .into_iter()
        .find(|path| path.is_file())
        .ok_or_else(|| "Bridge 启动失败：未找到 Bridge 程序。".to_string())?;
    let mut command = Command::new(path);
    command.env("LMM_BRIDGE_TOKEN", &token);
    command.env("LMM_DATA_ROOT", root);
    command.env("LMM_LEGACY_ROOT", root);
    configure_release_process(&mut command, &log_root(app).join("bridge.log"))
        .map_err(|error| format!("Bridge 日志初始化失败：{error}"))?;
    let child = command.spawn().map_err(|error| format!("Bridge 启动失败：{error}"))?;
    Ok((child, token))
}

fn wait_for_local_bridge(process: &BridgeProcess, timeout: Duration) -> Result<(), String> {
    let deadline = Instant::now() + timeout;
    loop {
        if bridge_port_state() == BridgePortState::LocalMediaManager {
            return Ok(());
        }
        let mut guard = process.0.lock().unwrap_or_else(|poison| poison.into_inner());
        if let Some(child) = guard.as_mut() {
            if let Ok(Some(status)) = child.try_wait() {
                *guard = None;
                return Err(format!("Bridge 启动后退出：{status}"));
            }
        } else {
            return Err("本地 Bridge 未运行。".into());
        }
        drop(guard);
        if Instant::now() >= deadline {
            return Err("等待本地 Bridge 健康超时，请查看 bridge.log。".into());
        }
        thread::sleep(Duration::from_millis(100));
    }
}

fn request_bridge_graceful_shutdown(session_token: &str) {
    if session_token.is_empty() {
        return;
    }
    let address = SocketAddr::from(([127, 0, 0, 1], 47831));
    let Ok(mut stream) = TcpStream::connect_timeout(&address, Duration::from_millis(250)) else {
        return;
    };
    let _ = stream.set_read_timeout(Some(Duration::from_millis(400)));
    let _ = stream.set_write_timeout(Some(Duration::from_millis(400)));
    let req = format!(
        "POST /api/system/shutdown HTTP/1.1\r\nHost: 127.0.0.1:47831\r\nX-LMM-Session: {session_token}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
    );
    let _ = stream.write_all(req.as_bytes());
    let mut discard = [0u8; 256];
    let _ = stream.read(&mut discard);
}

fn stop_managed_bridge(process: &BridgeProcess, token: Option<&BridgeSessionToken>) {
    let session_token = token
        .map(|t| {
            let mut guard = t.0.lock().unwrap_or_else(|poison| poison.into_inner());
            std::mem::take(&mut *guard)
        })
        .unwrap_or_default();
    let child_opt = process.0.lock().unwrap_or_else(|poison| poison.into_inner()).take();
    let Some(mut child) = child_opt else {
        return;
    };
    if !session_token.is_empty() {
        request_bridge_graceful_shutdown(&session_token);
        let deadline = Instant::now() + Duration::from_millis(2500);
        while Instant::now() < deadline {
            match child.try_wait() {
                Ok(Some(_)) => return,
                Ok(None) => thread::sleep(Duration::from_millis(50)),
                Err(_) => break,
            }
        }
    }
    let _ = child.kill();
    let _ = child.wait();
}

#[tauri::command]
async fn save_client_runtime(app: AppHandle, settings: ClientRuntimeSettings) -> Result<ClientRuntimeSettings, String> {
    tauri::async_runtime::spawn_blocking(move || {
        let value = normalized_runtime(settings)?;
        let lifecycle = app.state::<BridgeLifecycle>();
        let process = app.state::<BridgeProcess>();
        let token = app.state::<BridgeSessionToken>();
        let job = app.state::<BridgeJobObject>();
        let _transition = lifecycle.0.lock().unwrap_or_else(|poison| poison.into_inner());
        let current = read_runtime(&app);
        let mut started_here = false;
        if value.server_mode == "Local" {
            let root = data_root(&app)?;
            ensure_data_root(&root)?;
            let managed_running = {
                let mut guard = process.0.lock().unwrap_or_else(|poison| poison.into_inner());
                if let Some(child) = guard.as_mut() {
                    match child.try_wait() {
                        Ok(None) => true,
                        Ok(Some(_)) | Err(_) => {
                            *guard = None;
                            false
                        }
                    }
                } else {
                    false
                }
            };
            if !managed_running {
                match bridge_port_state() {
                    BridgePortState::LocalMediaManager => {
                        return Err("检测到其他 Local Media Manager Bridge 正在使用端口 47831，请先关闭它。".into());
                    }
                    BridgePortState::UnknownService => {
                        return Err("端口 47831 已被其他程序占用，无法安全切回本机服务。".into());
                    }
                    BridgePortState::Available => {
                        run_local_migration(&app, &root)?;
                        let (child, new_token) = spawn_local_bridge(&app, &root)?;
                        job.assign(&child);
                        *process.0.lock().unwrap_or_else(|poison| poison.into_inner()) = Some(child);
                        *token.0.lock().unwrap_or_else(|poison| poison.into_inner()) = new_token;
                        started_here = true;
                    }
                }
            }
            if let Err(error) = wait_for_local_bridge(&process, Duration::from_secs(15)) {
                if started_here {
                    stop_managed_bridge(&process, Some(&token));
                }
                return Err(error);
            }
        }
        if let Err(error) = persist_runtime(&app, &value) {
            if started_here {
                stop_managed_bridge(&process, Some(&token));
            }
            return Err(format!("保存运行时配置失败：{error}"));
        }
        if value.server_mode == "Remote" && current.server_mode.eq_ignore_ascii_case("Local") {
            stop_managed_bridge(&process, Some(&token));
        }
        Ok(value)
    })
    .await
    .map_err(|error| format!("运行时切换任务异常：{error}"))?
}

fn playback_settings_path(app: &AppHandle) -> PathBuf {
    runtime_root(app).join("client-playback.json")
}

#[tauri::command]
fn get_client_playback(app: AppHandle) -> ClientPlaybackSettings {
    fs::read(playback_settings_path(&app))
        .ok()
        .and_then(|bytes| serde_json::from_slice(&bytes).ok())
        .unwrap_or_default()
}

#[tauri::command]
fn save_client_playback(app: AppHandle, settings: ClientPlaybackSettings) -> Result<ClientPlaybackSettings, String> {
    let value = ClientPlaybackSettings {
        player_path: settings.player_path.trim().to_string(),
        use_system_default: settings.use_system_default,
    };
    let root = runtime_root(&app);
    fs::create_dir_all(&root).map_err(|e| e.to_string())?;
    let path = playback_settings_path(&app);
    let tmp = root.join("client-playback.json.tmp");
    fs::write(&tmp, serde_json::to_vec_pretty(&value).map_err(|e| e.to_string())?).map_err(|e| e.to_string())?;
    fs::rename(&tmp, &path).map_err(|e| e.to_string())?;
    Ok(value)
}

#[tauri::command]
fn bridge_session_token(token: tauri::State<'_, BridgeSessionToken>) -> String {
    token.0.lock().unwrap_or_else(|poison| poison.into_inner()).clone()
}

#[tauri::command]
fn close_local_media_manager(app: AppHandle) {
    flush_main_window_state(&app);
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

#[cfg(windows)]
mod win_dialogs {
    use std::{ffi::c_void, mem::size_of, path::Path, ptr};
    use windows_sys::{
        Win32::{
            Foundation::HWND,
            System::Com::{
                CLSCTX_INPROC_SERVER, COINIT_APARTMENTTHREADED, COINIT_DISABLE_OLE1DDE,
                CoCreateInstance, CoInitializeEx, CoTaskMemFree, CoUninitialize,
            },
            UI::Controls::Dialogs::{
                CommDlgExtendedError, GetOpenFileNameW, GetSaveFileNameW, OFN_EXPLORER,
                OFN_FILEMUSTEXIST, OFN_NOCHANGEDIR, OFN_OVERWRITEPROMPT, OFN_PATHMUSTEXIST,
                OPENFILENAMEW,
            },
        },
        core::GUID,
    };

    const CLSID_FILE_OPEN_DIALOG: GUID = GUID {
        data1: 0xDC1C5A9C,
        data2: 0xE88A,
        data3: 0x4DDE,
        data4: [0xA5, 0xA1, 0x60, 0xF8, 0x2A, 0x20, 0xAE, 0xF7],
    };
    const IID_IFILE_OPEN_DIALOG: GUID = GUID {
        data1: 0xD57C7288,
        data2: 0xD4AD,
        data3: 0x4768,
        data4: [0xBE, 0x02, 0x9D, 0x96, 0x95, 0x32, 0xD9, 0x60],
    };
    const FOS_NOCHANGEDIR: u32 = 0x0000_0008;
    const FOS_PICKFOLDERS: u32 = 0x0000_0020;
    const FOS_FORCEFILESYSTEM: u32 = 0x0000_0040;
    const SIGDN_FILESYSPATH: u32 = 0x8005_8000;
    const HRESULT_CANCELLED: i32 = 0x8007_04C7_u32 as i32;

    struct ComGuard(bool);
    impl Drop for ComGuard {
        fn drop(&mut self) {
            if self.0 {
                unsafe { CoUninitialize() };
            }
        }
    }

    pub fn to_wide_nul(text: &str) -> Vec<u16> {
        text.encode_utf16().chain(std::iter::once(0)).collect()
    }

    pub fn build_filter_wide(pairs: &[(&str, &str)]) -> Vec<u16> {
        let mut out = Vec::new();
        for (label, pattern) in pairs {
            out.extend(label.encode_utf16());
            out.push(0);
            out.extend(pattern.encode_utf16());
            out.push(0);
        }
        out.push(0);
        out
    }

    pub fn pick_folder() -> Result<Option<String>, String> {
        unsafe {
            let init_hr = CoInitializeEx(ptr::null(), (COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE) as u32);
            // S_OK (0) or S_FALSE (1) mean COM is initialized and must be balanced with CoUninitialize.
            // RPC_E_CHANGED_MODE (0x80010106) means COM is already initialized on this thread.
            let should_uninit = init_hr >= 0;
            if init_hr < 0 && init_hr != 0x8001_0106_u32 as i32 {
                return Err(format!("文件夹选择器 COM 初始化失败：0x{:08X}", init_hr as u32));
            }
            let _com_guard = ComGuard(should_uninit);

            let mut dialog_ptr: *mut c_void = ptr::null_mut();
            let hr = CoCreateInstance(
                &CLSID_FILE_OPEN_DIALOG,
                ptr::null_mut(),
                CLSCTX_INPROC_SERVER,
                &IID_IFILE_OPEN_DIALOG,
                &mut dialog_ptr,
            );
            if hr < 0 || dialog_ptr.is_null() {
                return Err(format!("文件夹选择器创建失败：0x{:08X}", hr as u32));
            }

            let vtbl = *(dialog_ptr as *const *const *const c_void);
            let release: unsafe extern "system" fn(*mut c_void) -> u32 = std::mem::transmute(*vtbl.add(2));
            let show: unsafe extern "system" fn(*mut c_void, HWND) -> i32 = std::mem::transmute(*vtbl.add(3));
            let set_options: unsafe extern "system" fn(*mut c_void, u32) -> i32 = std::mem::transmute(*vtbl.add(9));
            let get_options: unsafe extern "system" fn(*mut c_void, *mut u32) -> i32 = std::mem::transmute(*vtbl.add(10));
            let get_result: unsafe extern "system" fn(*mut c_void, *mut *mut c_void) -> i32 = std::mem::transmute(*vtbl.add(20));

            let mut options = 0u32;
            let _ = get_options(dialog_ptr, &mut options);
            let _ = set_options(dialog_ptr, options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_NOCHANGEDIR);

            let show_hr = show(dialog_ptr, ptr::null_mut());
            if show_hr == HRESULT_CANCELLED {
                release(dialog_ptr);
                return Ok(None);
            }
            if show_hr < 0 {
                release(dialog_ptr);
                return Err(format!("文件夹选择器打开失败：0x{:08X}", show_hr as u32));
            }

            let mut item_ptr: *mut c_void = ptr::null_mut();
            let res_hr = get_result(dialog_ptr, &mut item_ptr);
            release(dialog_ptr);
            if res_hr < 0 || item_ptr.is_null() {
                return Err(format!("读取所选文件夹失败：0x{:08X}", res_hr as u32));
            }

            let item_vtbl = *(item_ptr as *const *const *const c_void);
            let item_release: unsafe extern "system" fn(*mut c_void) -> u32 = std::mem::transmute(*item_vtbl.add(2));
            let get_display_name: unsafe extern "system" fn(*mut c_void, u32, *mut *mut u16) -> i32 =
                std::mem::transmute(*item_vtbl.add(5));

            let mut path_ptr: *mut u16 = ptr::null_mut();
            let name_hr = get_display_name(item_ptr, SIGDN_FILESYSPATH, &mut path_ptr);
            item_release(item_ptr);
            if name_hr < 0 || path_ptr.is_null() {
                return Err(format!("解析文件夹路径失败：0x{:08X}", name_hr as u32));
            }

            let mut len = 0usize;
            while *path_ptr.add(len) != 0 {
                len += 1;
            }
            let selected = String::from_utf16_lossy(std::slice::from_raw_parts(path_ptr, len));
            CoTaskMemFree(path_ptr.cast());
            Ok((!selected.trim().is_empty()).then_some(selected))
        }
    }

    pub fn pick_open_file(filters: &[(&str, &str)], default_directory: Option<&str>) -> Result<Option<String>, String> {
        let filter_wide = build_filter_wide(filters);
        let init_dir_wide = default_directory
            .map(str::trim)
            .filter(|dir| !dir.is_empty() && Path::new(dir).is_dir())
            .map(to_wide_nul);
        let mut buffer = vec![0u16; 32768];
        let mut ofn: OPENFILENAMEW = unsafe { std::mem::zeroed() };
        ofn.lStructSize = size_of::<OPENFILENAMEW>() as u32;
        ofn.lpstrFilter = filter_wide.as_ptr();
        ofn.nFilterIndex = 1;
        ofn.lpstrFile = buffer.as_mut_ptr();
        ofn.nMaxFile = buffer.len() as u32;
        ofn.lpstrInitialDir = init_dir_wide.as_ref().map_or(ptr::null(), |v| v.as_ptr());
        ofn.Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR;

        let ok = unsafe { GetOpenFileNameW(&mut ofn) };
        if ok == 0 {
            let err = unsafe { CommDlgExtendedError() };
            if err == 0 {
                return Ok(None);
            }
            return Err(format!("文件选择器打开失败：0x{err:08X}"));
        }
        let end = buffer.iter().position(|&c| c == 0).unwrap_or(buffer.len());
        let selected = String::from_utf16_lossy(&buffer[..end]).trim().to_string();
        Ok((!selected.is_empty()).then_some(selected))
    }

    pub fn pick_save_file(suggested_name: &str) -> Result<Option<String>, String> {
        let safe_name: String = suggested_name
            .chars()
            .filter(|c| !matches!(c, '\\' | '/' | ':' | '*' | '?' | '"' | '<' | '>' | '|'))
            .collect();
        let safe_name = if safe_name.trim().is_empty() { "export.csv" } else { safe_name.trim() };
        let filters: &[(&str, &str)] = if safe_name.to_ascii_lowercase().ends_with(".zip") {
            &[("ZIP archive (*.zip)", "*.zip"), ("All files (*.*)", "*.*")]
        } else if safe_name.to_ascii_lowercase().ends_with(".json") {
            &[("JSON files (*.json)", "*.json"), ("All files (*.*)", "*.*")]
        } else {
            &[("CSV files (*.csv)", "*.csv"), ("All files (*.*)", "*.*")]
        };
        let filter_wide = build_filter_wide(filters);
        let mut buffer = vec![0u16; 32768];
        let name_wide: Vec<u16> = safe_name.encode_utf16().collect();
        let copy_len = name_wide.len().min(buffer.len() - 1);
        buffer[..copy_len].copy_from_slice(&name_wide[..copy_len]);

        let mut ofn: OPENFILENAMEW = unsafe { std::mem::zeroed() };
        ofn.lStructSize = size_of::<OPENFILENAMEW>() as u32;
        ofn.lpstrFilter = filter_wide.as_ptr();
        ofn.nFilterIndex = 1;
        ofn.lpstrFile = buffer.as_mut_ptr();
        ofn.nMaxFile = buffer.len() as u32;
        ofn.Flags = OFN_EXPLORER | OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR;

        let ok = unsafe { GetSaveFileNameW(&mut ofn) };
        if ok == 0 {
            let err = unsafe { CommDlgExtendedError() };
            if err == 0 {
                return Ok(None);
            }
            return Err(format!("保存位置选择器打开失败：0x{err:08X}"));
        }
        let end = buffer.iter().position(|&c| c == 0).unwrap_or(buffer.len());
        let selected = String::from_utf16_lossy(&buffer[..end]).trim().to_string();
        Ok((!selected.is_empty()).then_some(selected))
    }
}

#[tauri::command]
async fn choose_directory() -> Result<Option<String>, String> {
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(win_dialogs::pick_folder)
            .await
            .map_err(|error| format!("文件夹选择器任务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        Err("当前平台不支持本地文件夹选择器。".into())
    }
}

#[tauri::command]
async fn choose_file(app: AppHandle, file_kind: Option<String>, default_directory: Option<String>) -> Result<Option<String>, String> {
    #[cfg(windows)]
    {
        let selected = tauri::async_runtime::spawn_blocking(move || {
            let filters: &[(&str, &str)] = match file_kind.as_deref() {
                Some("backup") => &[("Local Media Manager backup (*.zip)", "*.zip"), ("All files (*.*)", "*.*")],
                Some("image") => &[("Image files", "*.jpg;*.jpeg;*.png;*.webp;*.gif;*.bmp"), ("All files (*.*)", "*.*")],
                Some("video") => &[("Video files", "*.mp4;*.mkv;*.avi;*.mov;*.wmv;*.m4v;*.ts;*.webm"), ("All files (*.*)", "*.*")],
                Some("nfo") => &[("NFO files (*.nfo)", "*.nfo"), ("All files (*.*)", "*.*")],
                Some("executable") => &[("Applications (*.exe)", "*.exe"), ("All files (*.*)", "*.*")],
                Some("archive") => &[("Docker image archive (*.tar)", "*.tar"), ("All files (*.*)", "*.*")],
                Some("config") => &[("Configuration files", "*.json;*.zip"), ("All files (*.*)", "*.*")],
                _ => &[("All files (*.*)", "*.*")],
            };
            win_dialogs::pick_open_file(filters, default_directory.as_deref())
        })
        .await
        .map_err(|error| format!("文件选择器任务异常：{error}"))??;
        if let Some(ref path) = selected {
            app.state::<ApprovedDialogPaths>().approve_read(Path::new(path));
        }
        Ok(selected)
    }
    #[cfg(not(windows))]
    {
        let _ = (app, file_kind, default_directory);
        Err("当前平台不支持本地文件选择器。".into())
    }
}

#[tauri::command]
async fn choose_save_file(app: AppHandle, suggested_name: String) -> Result<Option<String>, String> {
    #[cfg(windows)]
    {
        let selected = tauri::async_runtime::spawn_blocking(move || win_dialogs::pick_save_file(&suggested_name))
            .await
            .map_err(|error| format!("保存位置选择器任务异常：{error}"))??;
        if let Some(ref path) = selected {
            app.state::<ApprovedDialogPaths>().approve_write(Path::new(path));
        }
        Ok(selected)
    }
    #[cfg(not(windows))]
    {
        let _ = (app, suggested_name);
        Err("当前平台不支持本地保存选择器。".into())
    }
}

fn decode_percent_utf8(input: &str) -> Result<String, String> {
    let bytes = input.as_bytes();
    let mut out = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i] == b'%' {
            if i + 2 >= bytes.len() {
                return Err("路径编码无效。".into());
            }
            let hi = (bytes[i + 1] as char).to_digit(16).ok_or_else(|| "路径编码无效。".to_string())?;
            let lo = (bytes[i + 2] as char).to_digit(16).ok_or_else(|| "路径编码无效。".to_string())?;
            out.push(((hi << 4) | lo) as u8);
            i += 3;
        } else {
            out.push(bytes[i]);
            i += 1;
        }
    }
    String::from_utf8(out).map_err(|_| "路径不是有效的 UTF-8 编码。".to_string())
}

#[derive(Deserialize)]
struct LegacyWriteDownloadPayload {
    path: String,
    bytes: Vec<u8>,
}

#[tauri::command]
async fn write_download_file(app: AppHandle, request: Request<'_>) -> Result<(), String> {
    let (target_path, payload): (String, Vec<u8>) = match request.body() {
        InvokeBody::Raw(raw) => {
            let encoded = request
                .headers()
                .get("x-lmm-path")
                .and_then(|value| value.to_str().ok())
                .ok_or_else(|| "缺少保存路径请求头。".to_string())?;
            (decode_percent_utf8(encoded)?, raw.clone())
        }
        InvokeBody::Json(value) => {
            let parsed: LegacyWriteDownloadPayload =
                serde_json::from_value(value.clone()).map_err(|error| format!("保存参数无效：{error}"))?;
            (parsed.path, parsed.bytes)
        }
    };
    let target = PathBuf::from(&target_path);
    if !target.is_absolute() {
        return Err("保存位置必须是绝对路径。".to_string());
    }
    if !app.state::<ApprovedDialogPaths>().is_write_approved(&target) {
        return Err("拒绝写入未经用户保存对话框确认的路径。".to_string());
    }
    tauri::async_runtime::spawn_blocking(move || {
        std::fs::write(target, payload).map_err(|error| format!("保存文件失败：{error}"))
    })
    .await
    .map_err(|error| format!("保存文件任务异常：{error}"))?
}

#[tauri::command]
async fn choose_image_file(app: AppHandle) -> Result<Option<String>, String> {
    #[cfg(windows)]
    {
        let selected = tauri::async_runtime::spawn_blocking(|| {
            win_dialogs::pick_open_file(
                &[("Images (*.jpg;*.jpeg;*.png;*.webp;*.gif)", "*.jpg;*.jpeg;*.png;*.webp;*.gif")],
                None,
            )
        })
        .await
        .map_err(|error| format!("图片选择器任务异常：{error}"))??;
        if let Some(ref path) = selected {
            app.state::<ApprovedDialogPaths>().approve_read(Path::new(path));
        }
        Ok(selected)
    }
    #[cfg(not(windows))]
    {
        let _ = app;
        Err("当前平台不支持本地图片选择器。".into())
    }
}

#[tauri::command]
async fn read_image_file(app: AppHandle, path: String) -> Result<Response, String> {
    let candidate = PathBuf::from(&path);
    if !candidate.is_absolute() {
        return Err("图片路径必须是绝对路径。".into());
    }
    if !app.state::<ApprovedDialogPaths>().is_read_approved(&candidate) {
        return Err("拒绝读取未经用户文件对话框选中的本地文件。".into());
    }
    tauri::async_runtime::spawn_blocking(move || {
        let path = candidate;
        let extension = path
            .extension()
            .and_then(|value| value.to_str())
            .unwrap_or("")
            .to_ascii_lowercase();
        if !matches!(extension.as_str(), "jpg" | "jpeg" | "png" | "webp" | "gif") {
            return Err("不支持的图片扩展名。".into());
        }
        let metadata = fs::metadata(&path).map_err(|e| e.to_string())?;
        if metadata.len() > 64 * 1024 * 1024 {
            return Err("图片超过 64 MB 安全限制。".into());
        }
        let bytes = fs::read(path).map_err(|e| e.to_string())?;
        Ok(Response::new(bytes))
    })
    .await
    .map_err(|error| format!("读取图片任务异常：{error}"))?
}

fn build_binary_candidates(
    env_override: Option<OsString>,
    resource_dir: Option<PathBuf>,
    include_dev_fallbacks: bool,
    folder: &str,
    exe: &str,
) -> Vec<PathBuf> {
    let mut candidates = Vec::new();
    if let Some(path) = env_override {
        candidates.push(PathBuf::from(path));
    }
    if let Some(resources) = resource_dir {
        candidates.push(resources.join(folder).join(exe));
        candidates.push(resources.join("resources").join(folder).join(exe));
    }
    if include_dev_fallbacks {
        let manifest_dir = PathBuf::from(env!("CARGO_MANIFEST_DIR"));
        candidates.push(manifest_dir.join("resources").join(folder).join(exe));
        let project = if folder == "bridge" { "LocalMediaManager.Bridge" } else { "LocalMediaManager.Migration" };
        candidates.push(
            manifest_dir
                .join("..")
                .join("backend")
                .join(project)
                .join("bin")
                .join("Debug")
                .join("net8.0")
                .join(exe),
        );
    }
    candidates
}

fn bridge_candidates_from(app: &impl Manager<tauri::Wry>) -> Vec<PathBuf> {
    build_binary_candidates(
        std::env::var_os("LMM_BRIDGE_PATH"),
        app.path().resource_dir().ok(),
        cfg!(debug_assertions),
        "bridge",
        "LocalMediaManager.Bridge.exe",
    )
}

fn migration_candidates_from(app: &impl Manager<tauri::Wry>) -> Vec<PathBuf> {
    build_binary_candidates(
        std::env::var_os("LMM_MIGRATION_PATH"),
        app.path().resource_dir().ok(),
        cfg!(debug_assertions),
        "migration",
        "LocalMediaManager.Migration.exe",
    )
}

fn configure_release_process(command: &mut Command, log_path: &Path) -> std::io::Result<()> {
    if cfg!(debug_assertions) {
        return Ok(());
    }
    if let Some(parent) = log_path.parent() {
        fs::create_dir_all(parent)?;
    }
    rotate_log(log_path)?;
    let output = OpenOptions::new().create(true).append(true).open(log_path)?;
    command.stdout(Stdio::from(output.try_clone()?)).stderr(Stdio::from(output));
    #[cfg(windows)]
    command.creation_flags(0x0800_0000);
    Ok(())
}

fn rotate_log(path: &Path) -> std::io::Result<()> {
    const MAX_LOG_BYTES: u64 = 5 * 1024 * 1024;
    if path.metadata().map(|metadata| metadata.len()).unwrap_or(0) < MAX_LOG_BYTES {
        return Ok(());
    }
    let rotated = path.with_extension("log.1");
    if rotated.exists() {
        fs::remove_file(&rotated)?;
    }
    fs::rename(path, rotated)
}

#[derive(Debug, PartialEq)]
enum BridgePortState {
    Available,
    LocalMediaManager,
    UnknownService,
}

#[tauri::command]
async fn open_directory_local(path: String) -> Result<String, String> {
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(move || {
            let value = path.trim();
            if value.is_empty() {
                return Err("目录路径为空。".into());
            }
            let directory = PathBuf::from(value);
            if !directory.is_absolute() {
                return Err("目录路径必须是绝对路径。".into());
            }
            if !directory.is_dir() {
                return Err("目录不存在或不可访问。".into());
            }
            Command::new("explorer.exe")
                .arg(directory.as_os_str())
                .spawn()
                .map_err(|_| "无法启动 Windows 文件资源管理器。".to_string())?;
            Ok("已打开目录。".into())
        })
        .await
        .map_err(|error| format!("打开目录任务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        let _ = path;
        Err("当前平台不支持打开本地目录。".into())
    }
}

#[cfg(windows)]
fn format_reveal_argument(path: &Path) -> String {
    format!("/select,\"{}\"", path.display())
}

#[tauri::command]
async fn reveal_file_local(path: String) -> Result<String, String> {
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(move || {
            let value = path.trim();
            if value.is_empty() {
                return Err("文件路径为空。".into());
            }
            let file = PathBuf::from(value);
            if !file.is_absolute() {
                return Err("文件路径必须是绝对路径。".into());
            }
            if !file.is_file() {
                return Err("文件不存在或不可访问。".into());
            }
            let argument = format_reveal_argument(&file);
            Command::new("explorer.exe")
                .raw_arg(argument)
                .spawn()
                .map_err(|_| "无法启动 Windows 文件资源管理器。".to_string())?;
            Ok("已定位文件。".into())
        })
        .await
        .map_err(|error| format!("定位文件任务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        let _ = path;
        Err("当前平台不支持定位本地文件。".into())
    }
}

#[tauri::command]
async fn open_url_local(url: String) -> Result<String, String> {
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(move || {
            let value = url.trim();
            let Some((scheme, remainder)) = value.split_once("://") else {
                return Err("仅支持有效的 HTTP 或 HTTPS 网址。".into());
            };
            if !matches!(scheme.to_ascii_lowercase().as_str(), "http" | "https")
                || remainder.is_empty()
                || remainder.chars().any(|character| character.is_whitespace() || character.is_control())
                || remainder.split(['/', '?', '#']).next().is_none_or(|host| host.is_empty())
            {
                return Err("仅支持有效的 HTTP 或 HTTPS 网址。".into());
            }
            use windows_sys::Win32::UI::Shell::ShellExecuteW;
            use windows_sys::Win32::UI::WindowsAndMessaging::SW_SHOWNORMAL;
            let verb = win_dialogs::to_wide_nul("open");
            let target = win_dialogs::to_wide_nul(value);
            let result = unsafe {
                ShellExecuteW(
                    std::ptr::null_mut(),
                    verb.as_ptr(),
                    target.as_ptr(),
                    std::ptr::null(),
                    std::ptr::null(),
                    SW_SHOWNORMAL,
                )
            };
            if (result as isize) <= 32 {
                return Err("无法使用系统默认程序打开网址。".into());
            }
            Ok("已用系统默认程序打开网址。".into())
        })
        .await
        .map_err(|error| format!("打开网址任务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        let _ = url;
        Err("当前平台不支持打开本地网址。".into())
    }
}

fn validate_http_url(raw: &str) -> Result<tauri::Url, String> {
    let trimmed = raw.trim();
    if trimmed.is_empty()
        || trimmed.chars().any(|c| c.is_whitespace() || c.is_control())
    {
        return Err("Amane 服务地址格式无效。".into());
    }
    let parsed = tauri::Url::parse(trimmed).map_err(|_| "Amane 服务地址必须是合法的 HTTP 或 HTTPS 网址。".to_string())?;
    if !matches!(parsed.scheme(), "http" | "https") || parsed.host_str().is_none() || !parsed.username().is_empty() {
        return Err("仅支持不含账号密码的 HTTP 或 HTTPS 网址。".into());
    }
    Ok(parsed)
}

fn build_amane_autologin_script(token: &str) -> String {
    let trimmed = token.trim();
    if trimmed.is_empty() {
        return String::new();
    }
    let json_token = serde_json::to_string(trimmed).unwrap_or_else(|_| "\"\"".to_string());
    format!(
        r#"(function(){{
  try {{
    var tk = {json_token};
    var sig = tk.length + ':' + tk.slice(0, 4) + ':' + tk.slice(-4);
    if (window.sessionStorage.getItem('__lmm_amane_autologin') === sig) return;
    var ok = false;
    try {{
      var xhr = new XMLHttpRequest();
      xhr.open('GET', '/api/system/desktop', false);
      xhr.withCredentials = true;
      xhr.setRequestHeader('Authorization', 'Bearer ' + tk);
      xhr.send(null);
      if (xhr.status >= 200 && xhr.status < 300) {{
        ok = true;
        window.sessionStorage.setItem('__lmm_amane_autologin', sig);
      }}
    }} catch (_syncErr) {{}}
    if (!ok) {{
      fetch('/api/system/desktop', {{
        headers: {{ Authorization: 'Bearer ' + tk }},
        credentials: 'same-origin'
      }}).then(function(res){{
        if (res && res.ok) {{
          window.sessionStorage.setItem('__lmm_amane_autologin', sig);
          window.location.reload();
        }}
      }}).catch(function(){{}});
    }}
  }} catch (_e) {{}}
}})();"#
    )
}

#[tauri::command]
async fn open_amane_web_window(app: AppHandle, url: String, token: String) -> Result<String, String> {
    let parsed = validate_http_url(&url)?;
    if let Some(existing) = app.get_webview_window("lmm-amane-web") {
        let _ = existing.close();
    }
    let script = build_amane_autologin_script(&token);
    let mut builder = tauri::WebviewWindowBuilder::new(
        &app,
        "lmm-amane-web",
        tauri::WebviewUrl::External(parsed),
    )
    .title("Amane 管理控制台")
    .inner_size(1280.0, 820.0)
    .center();
    if !script.is_empty() {
        builder = builder.initialization_script(&script);
    }
    builder
        .build()
        .map_err(|error| format!("打开 Amane 网页窗口失败：{error}"))?;
    Ok(if token.trim().is_empty() {
        "已打开 Amane 网页窗口（未填写 Token）。".into()
    } else {
        "已打开 Amane 网页窗口并自动填入登录凭证。".into()
    })
}

fn normalize_media_extension(extension: &str) -> String {
    let trimmed = extension.trim().trim_start_matches('.');
    if !trimmed.is_empty() && trimmed.len() <= 12 && trimmed.chars().all(|c| c.is_ascii_alphanumeric()) {
        format!(".{}", trimmed.to_ascii_lowercase())
    } else {
        ".mp4".to_string()
    }
}

#[cfg(windows)]
fn remote_player_arguments(
    player_path: &Path,
    normalized_extension: &str,
    relay_url: &str,
    use_associated_template: bool,
) -> Vec<String> {
    if playback_relay::is_xmp_player(player_path) {
        return vec![playback_relay::encode_thunder_url(relay_url)];
    }
    if use_associated_template {
        default_player_arguments(normalized_extension, relay_url, true)
    } else {
        vec![relay_url.to_string()]
    }
}

#[tauri::command]
async fn open_media(player_path: String, source: String, extension: String, remote: bool) -> Result<(), String> {
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(move || {
            let normalized_extension = normalize_media_extension(&extension);
            if remote {
                playback_relay::parse_upstream_url(&source).map_err(|_| "远程播放地址无效。".to_string())?;
            } else if !Path::new(&source).is_file() {
                return Err("本地视频文件不存在。".into());
            }
            let (path, use_associated_template) = if !player_path.trim().is_empty() {
                let path = PathBuf::from(player_path.trim());
                let is_associated = default_player_for_extension(&normalized_extension).is_some_and(|associated| {
                    associated.to_string_lossy().eq_ignore_ascii_case(&path.to_string_lossy())
                });
                (path, is_associated)
            } else {
                match default_player_for_extension(&normalized_extension) {
                    Some(path) => (path, true),
                    None => {
                        use windows_sys::Win32::UI::Shell::{OAIF_ALLOW_REGISTRATION, OPENASINFO, SHOpenWithDialog};
                        let chooser_file = format!("LMM playback{}", normalized_extension);
                        let chooser_wide: Vec<u16> = chooser_file.encode_utf16().chain(std::iter::once(0)).collect();
                        let info = OPENASINFO {
                            pcszFile: chooser_wide.as_ptr(),
                            pcszClass: std::ptr::null(),
                            oaifInFlags: OAIF_ALLOW_REGISTRATION,
                        };
                        let result = unsafe { SHOpenWithDialog(std::ptr::null_mut(), &info) };
                        if result < 0 {
                            return Err(format!("Windows 选择应用界面启动失败：HRESULT 0x{:08X}", result as u32));
                        }
                        return Ok(());
                    }
                }
            };
            let exists = path.is_file();
            if !exists {
                if std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1") {
                    let safe_source = if remote {
                        format!("{}?ticket=REDACTED", source.split('?').next().unwrap_or(&source))
                    } else {
                        source.clone()
                    };
                    eprintln!(
                        "PlaybackSourceType={} PlayerPath={} PlayerExists=false LaunchAttempt=true Source={}",
                        if remote { "HttpStream" } else { "LocalFile" },
                        path.display(),
                        safe_source
                    );
                }
                return Err("配置的外部播放器不存在。".into());
            }
            let (launch_source, arguments) = if remote {
                let relay_url = playback_relay::register_remote_stream(&source, &normalized_extension)?;
                let arguments = remote_player_arguments(&path, &normalized_extension, &relay_url, use_associated_template);
                (relay_url, arguments)
            } else if use_associated_template {
                (source.clone(), default_player_arguments(&normalized_extension, &source, false))
            } else {
                (source.clone(), vec![source.clone()])
            };
            if std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1") {
                let safe_source = if remote {
                    playback_relay::redact_relay_url(&launch_source)
                } else {
                    launch_source
                };
                eprintln!(
                    "PlaybackSourceType={} PlayerPath={} PlayerExists={} LaunchAttempt=true Source={}",
                    if remote { "HttpStream" } else { "LocalFile" },
                    path.display(),
                    exists,
                    safe_source
                );
            }
            let child = Command::new(path).args(&arguments).spawn().map_err(|e| format!("外部播放器启动失败：{e}"))?;
            if std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1") {
                eprintln!("LaunchResult=success PlayerPID={}", child.id());
            }
            Ok(())
        })
        .await
        .map_err(|error| format!("播放器启动任务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        let _ = (player_path, source, extension, remote);
        Err("PlatformNotSupported: Windows 外部播放器仅支持 Windows Desktop。".into())
    }
}

#[cfg(windows)]
fn default_player_for_extension(extension: &str) -> Option<PathBuf> {
    use windows_sys::Win32::UI::Shell::{ASSOCF_NONE, ASSOCSTR_EXECUTABLE, AssocQueryStringW};
    let ext = if extension.starts_with('.') {
        extension.to_ascii_lowercase()
    } else {
        format!(".{extension}").to_ascii_lowercase()
    };
    let wide: Vec<u16> = ext.encode_utf16().chain(std::iter::once(0)).collect();
    let mut chars = 0u32;
    let hr = unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_EXECUTABLE, wide.as_ptr(), std::ptr::null(), std::ptr::null_mut(), &mut chars) };
    if chars == 0 || (hr < 0 && hr != 0x8007007a_u32 as i32) {
        return None;
    }
    let mut buffer = vec![0u16; chars as usize + 1];
    let mut capacity = buffer.len() as u32;
    let hr = unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_EXECUTABLE, wide.as_ptr(), std::ptr::null(), buffer.as_mut_ptr(), &mut capacity) };
    if hr < 0 {
        return None;
    }
    let end = buffer.iter().position(|value| *value == 0).unwrap_or(buffer.len());
    let path = PathBuf::from(String::from_utf16_lossy(&buffer[..end]));
    path.is_file().then_some(path)
}

#[cfg(windows)]
fn default_player_arguments(extension: &str, source: &str, remote: bool) -> Vec<String> {
    use windows_sys::Win32::Foundation::LocalFree;
    use windows_sys::Win32::UI::Shell::{ASSOCF_NONE, ASSOCSTR_COMMAND, AssocQueryStringW, CommandLineToArgvW};

    let ext = if extension.starts_with('.') {
        extension.to_ascii_lowercase()
    } else {
        format!(".{extension}").to_ascii_lowercase()
    };
    let wide: Vec<u16> = ext.encode_utf16().chain(std::iter::once(0)).collect();
    let mut chars = 0u32;
    let hr = unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_COMMAND, wide.as_ptr(), std::ptr::null(), std::ptr::null_mut(), &mut chars) };
    if chars == 0 || (hr < 0 && hr != 0x8007007a_u32 as i32) {
        return vec![source.to_string()];
    }
    let mut command = vec![0u16; chars as usize + 1];
    let mut capacity = command.len() as u32;
    if unsafe { AssocQueryStringW(ASSOCF_NONE, ASSOCSTR_COMMAND, wide.as_ptr(), std::ptr::null(), command.as_mut_ptr(), &mut capacity) } < 0 {
        return vec![source.to_string()];
    }
    let mut argc = 0i32;
    let argv = unsafe { CommandLineToArgvW(command.as_ptr(), &mut argc) };
    if argv.is_null() || argc < 1 {
        return vec![source.to_string()];
    }
    let parts: Vec<String> = unsafe { std::slice::from_raw_parts(argv, argc as usize) }
        .iter()
        .map(|value| {
            let mut len = 0usize;
            while unsafe { *value.add(len) } != 0 {
                len += 1;
            }
            String::from_utf16_lossy(unsafe { std::slice::from_raw_parts(*value, len) })
        })
        .collect();
    let _ = unsafe { LocalFree(argv.cast()) };
    expand_player_arguments(&parts[1..], source, remote)
}

#[cfg(windows)]
fn expand_player_arguments(template: &[String], source: &str, remote: bool) -> Vec<String> {
    let mut inserted = false;
    let mut arguments: Vec<String> = template
        .iter()
        .filter_map(|argument| {
            if argument == "%*" {
                return None;
            }
            let replacement = argument.replace("%1", source).replace("%L", source).replace("%l", source);
            if replacement != *argument {
                inserted = true;
            }
            Some(replacement)
        })
        .collect();
    if !inserted {
        arguments.push(source.to_string());
    }
    if remote {
        // Some file associations append local-file origin markers to the open verb.
        // They must not accompany a signed HTTP playback URL.
        let mut index = 0;
        while index + 1 < arguments.len() {
            let local_origin = (arguments[index].eq_ignore_ascii_case("/sopenfrom")
                && arguments[index + 1].eq_ignore_ascii_case("WndExplr"))
                || (arguments[index].eq_ignore_ascii_case("/sstartfrom")
                    && arguments[index + 1].eq_ignore_ascii_case("LocalFile"));
            if local_origin {
                arguments.drain(index..index + 2);
            } else {
                index += 1;
            }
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
    if stream
        .write_all(b"GET /health HTTP/1.1\r\nHost: 127.0.0.1:47831\r\nConnection: close\r\n\r\n")
        .is_err()
    {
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
    if is_local_media_manager_health(&response) {
        BridgePortState::LocalMediaManager
    } else {
        BridgePortState::UnknownService
    }
}

fn is_local_media_manager_health(response: &[u8]) -> bool {
    let text = String::from_utf8_lossy(response);
    text.starts_with("HTTP/1.1 200")
        && text.contains("\"product\":\"Local Media Manager\"")
        && text.contains("\"status\":\"ok\"")
}

static VC_RUNTIME_DIALOG_SHOWN: std::sync::atomic::AtomicBool =
    std::sync::atomic::AtomicBool::new(false);

fn check_missing_vc_dlls(system32: &Path) -> Vec<&'static str> {
    const REQUIRED: [&str; 3] = ["vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll"];
    if !system32.is_dir() {
        return Vec::new();
    }
    REQUIRED
        .iter()
        .copied()
        .filter(|name| !system32.join(name).is_file())
        .collect()
}

#[cfg(windows)]
fn system32_dir() -> PathBuf {
    let win_dir = std::env::var_os("SystemRoot")
        .or_else(|| std::env::var_os("WINDIR"))
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from("C:\\Windows"));
    win_dir.join("System32")
}

#[cfg(windows)]
fn open_url_shell(url: &str) {
    use windows_sys::Win32::UI::Shell::ShellExecuteW;
    use windows_sys::Win32::UI::WindowsAndMessaging::SW_SHOWNORMAL;
    let verb = win_dialogs::to_wide_nul("open");
    let target = win_dialogs::to_wide_nul(url);
    unsafe {
        ShellExecuteW(
            std::ptr::null_mut(),
            verb.as_ptr(),
            target.as_ptr(),
            std::ptr::null(),
            std::ptr::null(),
            SW_SHOWNORMAL,
        );
    }
}

#[cfg(windows)]
fn show_windows_error_dialog(title: &str, message: &str, download_url: Option<&str>) {
    use windows_sys::Win32::UI::WindowsAndMessaging::{
        IDYES, MB_ICONERROR, MB_OK, MB_YESNO, MessageBoxW,
    };
    let title_w = win_dialogs::to_wide_nul(title);
    let body = if let Some(url) = download_url {
        format!("{message}\n\n是否立即打开官方下载页面？\n{url}")
    } else {
        message.to_string()
    };
    let body_w = win_dialogs::to_wide_nul(&body);
    let flags = if download_url.is_some() {
        MB_YESNO | MB_ICONERROR
    } else {
        MB_OK | MB_ICONERROR
    };
    let clicked = unsafe {
        MessageBoxW(
            std::ptr::null_mut(),
            body_w.as_ptr(),
            title_w.as_ptr(),
            flags,
        )
    };
    if let Some(url) = download_url {
        if clicked == IDYES {
            open_url_shell(url);
        }
    }
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
struct LocalDockerScrapersStatus {
    docker_installed: bool,
    docker_running: bool,
    docker_version: String,
    stack_dir: String,
    compose_exists: bool,
    amane_port: u16,
    amane_exists: bool,
    amane_running: bool,
    amane_status: String,
    amane_url: String,
    amane_token_ready: bool,
    amane_token: String,
    meta_tube_port: u16,
    meta_tube_exists: bool,
    meta_tube_running: bool,
    meta_tube_status: String,
    meta_tube_url: String,
    configured_proxy: String,
    message: String,
}

fn validate_local_scraper_ports(amane_port: Option<u16>, meta_tube_port: Option<u16>) -> Result<(u16, u16), String> {
    let amane = amane_port.unwrap_or(18086);
    let metatube = meta_tube_port.unwrap_or(8080);
    if amane < 1024 {
        return Err(format!("Amane 端口无效（{amane}），请填写 1024～65535 之间的端口。"));
    }
    if metatube < 1024 {
        return Err(format!("MetaTube 端口无效（{metatube}），请填写 1024～65535 之间的端口。"));
    }
    if amane == metatube {
        return Err("Amane 与 MetaTube 端口不能相同。".into());
    }
    Ok((amane, metatube))
}

fn normalize_container_proxy_url(proxy_url: &str) -> Result<Option<String>, String> {
    let trimmed = proxy_url.trim();
    if trimmed.is_empty() {
        return Ok(None);
    }
    if trimmed.chars().any(|c| c.is_whitespace() || c.is_control()) {
        return Err("代理地址不能包含空格或控制字符。".into());
    }
    let Some((scheme, rest)) = trimmed.split_once("://") else {
        return Err("代理地址必须以 http:// 或 https:// 开头。".into());
    };
    let scheme_lower = scheme.to_ascii_lowercase();
    if scheme_lower != "http" && scheme_lower != "https" {
        return Err("代理地址仅支持 http:// 或 https:// 协议（不支持 socks5://）。".into());
    }
    let split_idx = rest.find(['/', '?', '#']).unwrap_or(rest.len());
    let (authority, suffix) = rest.split_at(split_idx);
    if authority.is_empty() {
        return Err("代理地址缺少主机名或端口。".into());
    }
    let (userinfo, host_port) = match authority.rsplit_once('@') {
        Some((u, h)) => (Some(u), h),
        None => (None, authority),
    };
    let (host, port_part) = if host_port.starts_with('[') {
        match host_port.find(']') {
            Some(end) => (&host_port[..=end], &host_port[end + 1..]),
            None => return Err("代理地址 IPv6 主机格式无效。".into()),
        }
    } else if let Some((h, _p)) = host_port.split_once(':') {
        (h, &host_port[h.len()..])
    } else {
        (host_port, "")
    };
    if host.is_empty() {
        return Err("代理地址缺少主机名。".into());
    }
    let container_host = if host.eq_ignore_ascii_case("127.0.0.1")
        || host.eq_ignore_ascii_case("localhost")
        || host == "[::1]"
    {
        "host.docker.internal"
    } else {
        host
    };
    let mut out = format!("{scheme_lower}://");
    if let Some(u) = userinfo {
        out.push_str(u);
        out.push('@');
    }
    out.push_str(container_host);
    out.push_str(port_part);
    out.push_str(suffix);
    Ok(Some(out))
}

fn render_local_scraper_compose_with_ports(amane_port: u16, meta_tube_port: u16) -> String {
    format!(
        concat!(
            "name: lmm-scrapers\n\n",
            "services:\n",
            "  amane:\n",
            "    image: ghcr.io/sqzw-x/amane:latest\n",
            "    container_name: lmm-amane\n",
            "    restart: unless-stopped\n",
            "    ports:\n",
            "      - \"127.0.0.1:{amane_port}:8000\"\n",
            "    environment:\n",
            "      AMANE_DATA_DIR: /data\n",
            "      AMANE_LOG_DIR: /data/logs\n",
            "      HTTP_PROXY: ${{SCRAPER_PROXY:-}}\n",
            "      HTTPS_PROXY: ${{SCRAPER_PROXY:-}}\n",
            "      NO_PROXY: localhost,127.0.0.1,host.docker.internal\n",
            "      TZ: Asia/Shanghai\n",
            "    extra_hosts:\n",
            "      - \"host.docker.internal:host-gateway\"\n",
            "    volumes:\n",
            "      - ./amane-data:/data\n\n",
            "  metatube:\n",
            "    image: ghcr.io/metatube-community/metatube-server:latest\n",
            "    container_name: lmm-metatube\n",
            "    restart: unless-stopped\n",
            "    command: [\"-dsn\", \"/config/metatube.db\", \"-db-auto-migrate\"]\n",
            "    ports:\n",
            "      - \"127.0.0.1:{meta_tube_port}:8080\"\n",
            "    environment:\n",
            "      PORT: \"8080\"\n",
            "      HTTP_PROXY: ${{SCRAPER_PROXY:-}}\n",
            "      HTTPS_PROXY: ${{SCRAPER_PROXY:-}}\n",
            "      NO_PROXY: localhost,127.0.0.1,host.docker.internal\n",
            "      TZ: Asia/Shanghai\n",
            "    extra_hosts:\n",
            "      - \"host.docker.internal:host-gateway\"\n",
            "    volumes:\n",
            "      - ./metatube-data:/config\n",
        ),
        amane_port = amane_port,
        meta_tube_port = meta_tube_port,
    )
}

fn render_local_scraper_compose() -> String {
    render_local_scraper_compose_with_ports(18086, 8080)
}

fn render_local_scraper_env(container_proxy: Option<&str>) -> String {
    let val = container_proxy.unwrap_or("").trim();
    format!("SCRAPER_PROXY={val}\n")
}

fn render_local_scraper_env_with_ports(container_proxy: Option<&str>, amane_port: u16, meta_tube_port: u16) -> String {
    let val = container_proxy.unwrap_or("").trim();
    format!("SCRAPER_PROXY={val}\nAMANE_PORT={amane_port}\nMETATUBE_PORT={meta_tube_port}\n")
}

fn read_configured_proxy_from_env(content: &str) -> String {
    for line in content.lines() {
        let trimmed = line.trim();
        if let Some(value) = trimmed.strip_prefix("SCRAPER_PROXY=") {
            return value.trim().trim_matches('"').trim_matches('\'').to_string();
        }
    }
    String::new()
}

fn read_port_from_env(content: &str, key: &str, default_port: u16) -> u16 {
    let prefix = format!("{key}=");
    for line in content.lines() {
        let trimmed = line.trim();
        if let Some(value) = trimmed.strip_prefix(&prefix) {
            let cleaned = value.trim().trim_matches('"').trim_matches('\'');
            if let Ok(port) = cleaned.parse::<u16>() {
                if port >= 1024 {
                    return port;
                }
            }
        }
    }
    default_port
}

fn is_http_ready_status(buf: &[u8]) -> bool {
    let text = String::from_utf8_lossy(buf);
    let first_line = text.lines().next().unwrap_or("");
    if !first_line.starts_with("HTTP/") {
        return false;
    }
    first_line
        .split_whitespace()
        .nth(1)
        .and_then(|code| code.parse::<u16>().ok())
        .is_some_and(|code| (100..500).contains(&code))
}

fn parse_reg_query_value(stdout: &str, value_name: &str) -> Option<String> {
    let target = value_name.trim().to_ascii_lowercase();
    for line in stdout.lines() {
        let trimmed = line.trim();
        if trimmed.is_empty() {
            continue;
        }
        let Some((name_part, rest)) = trimmed.split_once(char::is_whitespace) else {
            continue;
        };
        if !name_part.eq_ignore_ascii_case(&target) {
            continue;
        }
        let rest_trimmed = rest.trim_start();
        for reg_type in ["REG_SZ", "REG_EXPAND_SZ"] {
            if let Some(after_type) = rest_trimmed.strip_prefix(reg_type) {
                if after_type.starts_with(char::is_whitespace) {
                    let val = after_type.trim().trim_matches('"').trim();
                    if !val.is_empty() {
                        return Some(val.to_string());
                    }
                }
            }
        }
    }
    None
}

fn docker_install_root_from_cli(cli_path: &Path) -> Option<PathBuf> {
    let bin_dir = cli_path.parent()?;
    let resources_dir = bin_dir.parent()?;
    let install_root = resources_dir.parent()?;
    if bin_dir.file_name().and_then(|n| n.to_str()).is_some_and(|n| n.eq_ignore_ascii_case("bin"))
        && resources_dir.file_name().and_then(|n| n.to_str()).is_some_and(|n| n.eq_ignore_ascii_case("resources"))
    {
        return Some(install_root.to_path_buf());
    }
    None
}

fn collect_docker_install_roots(
    cli_in_path: Option<&Path>,
    registry_roots: &[String],
    program_files: Option<&str>,
    program_files_x86: Option<&str>,
    local_app_data: Option<&str>,
) -> Vec<PathBuf> {
    let mut roots = Vec::new();
    let mut seen = HashSet::new();
    let mut push_unique = |candidate: PathBuf| {
        let key = candidate.to_string_lossy().to_ascii_lowercase();
        if !key.is_empty() && seen.insert(key) {
            roots.push(candidate);
        }
    };
    if let Some(cli) = cli_in_path {
        if let Some(root) = docker_install_root_from_cli(cli) {
            push_unique(root);
        }
    }
    for raw in registry_roots {
        let trimmed = raw.trim().trim_matches('"');
        if !trimmed.is_empty() {
            push_unique(PathBuf::from(trimmed));
        }
    }
    for root in [program_files, program_files_x86].into_iter().flatten() {
        let trimmed = root.trim();
        if !trimmed.is_empty() {
            push_unique(PathBuf::from(trimmed).join("Docker").join("Docker"));
        }
    }
    if let Some(local) = local_app_data {
        let trimmed = local.trim();
        if !trimmed.is_empty() {
            push_unique(PathBuf::from(trimmed).join("Docker"));
        }
    }
    roots
}

fn find_docker_desktop_in_roots(roots: &[PathBuf]) -> Option<PathBuf> {
    roots
        .iter()
        .map(|root| root.join("Docker Desktop.exe"))
        .find(|path| path.is_file())
}

fn find_docker_cli_in_roots(roots: &[PathBuf]) -> Option<PathBuf> {
    roots
        .iter()
        .map(|root| root.join("resources").join("bin").join("docker.exe"))
        .find(|path| path.is_file())
}

fn parse_docker_inspect_running_status(raw: &str) -> (bool, bool, String) {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return (false, false, "未创建".into());
    }
    let mut parts = trimmed.splitn(2, '|');
    let running_str = parts.next().unwrap_or("").trim();
    let status_str = parts.next().unwrap_or("").trim();
    let running = running_str.eq_ignore_ascii_case("true");
    let display = if status_str.is_empty() {
        if running { "running".into() } else { "exited".into() }
    } else {
        status_str.to_string()
    };
    (true, running, display)
}

fn scraper_stack_dir(app: &AppHandle) -> Result<PathBuf, String> {
    let local_dir = app
        .path()
        .app_local_data_dir()
        .map_err(|error| format!("无法定位本机应用数据目录：{error}"))?;
    Ok(local_dir
        .parent()
        .map(|p| p.join("LocalMediaManagerScrapers"))
        .unwrap_or_else(|| local_dir.join("LocalMediaManagerScrapers")))
}

fn ensure_desktop_local_mode(app: &AppHandle) -> Result<(), String> {
    let runtime = read_runtime(app);
    let remote = runtime.server_mode.eq_ignore_ascii_case("Remote")
        || std::env::var("LMM_REMOTE_SERVER_URL")
            .ok()
            .filter(|v| !v.trim().is_empty())
            .is_some();
    if remote {
        return Err("仅 Windows 桌面端本机模式支持本机 Docker 刮削服务管理。".into());
    }
    Ok(())
}

#[cfg(windows)]
fn find_executable_in_path(name: &str) -> Option<PathBuf> {
    let path_var = std::env::var_os("PATH")?;
    for dir in std::env::split_paths(&path_var) {
        if dir.as_os_str().is_empty() {
            continue;
        }
        let candidate = dir.join(name);
        if candidate.is_file() {
            return Some(candidate);
        }
    }
    None
}

#[cfg(windows)]
fn query_windows_registry_value(key: &str, value_name: &str) -> Option<String> {
    const CREATE_NO_WINDOW: u32 = 0x0800_0000;
    let out = Command::new("reg.exe")
        .args(["query", key, "/v", value_name])
        .stdin(Stdio::null())
        .stdout(Stdio::piped())
        .stderr(Stdio::null())
        .creation_flags(CREATE_NO_WINDOW)
        .output()
        .ok()?;
    if !out.status.success() {
        return None;
    }
    let text = String::from_utf8_lossy(&out.stdout);
    parse_reg_query_value(&text, value_name)
}

#[cfg(windows)]
fn discover_docker_install_roots() -> Vec<PathBuf> {
    let cli_in_path = find_executable_in_path("docker.exe");
    let mut registry_roots = Vec::new();
    for (key, value_name) in [
        (r"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Docker Desktop", "InstallLocation"),
        (r"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Docker Desktop", "InstallLocation"),
        (r"HKLM\SOFTWARE\Docker Inc.\Docker\1.0", "AppPath"),
    ] {
        if let Some(val) = query_windows_registry_value(key, value_name) {
            registry_roots.push(val);
        }
    }
    let program_files = std::env::var("ProgramFiles").ok();
    let program_files_x86 = std::env::var("ProgramFiles(x86)").ok();
    let local_app_data = std::env::var("LOCALAPPDATA").ok();
    collect_docker_install_roots(
        cli_in_path.as_deref(),
        &registry_roots,
        program_files.as_deref(),
        program_files_x86.as_deref(),
        local_app_data.as_deref(),
    )
}

#[cfg(windows)]
fn resolve_docker_cli_executable() -> PathBuf {
    if let Some(cli) = find_executable_in_path("docker.exe") {
        return cli;
    }
    if let Some(cli) = find_docker_cli_in_roots(&discover_docker_install_roots()) {
        return cli;
    }
    PathBuf::from("docker")
}

#[cfg(windows)]
fn run_docker_command(cwd: Option<&Path>, args: &[&str]) -> Result<std::process::Output, std::io::Error> {
    const CREATE_NO_WINDOW: u32 = 0x0800_0000;
    let docker_exe = resolve_docker_cli_executable();
    let mut cmd = Command::new(&docker_exe);
    cmd.args(args)
        .stdin(Stdio::null())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .creation_flags(CREATE_NO_WINDOW);
    if let Some(bin_dir) = docker_exe.parent().filter(|p| !p.as_os_str().is_empty()) {
        let existing = std::env::var_os("PATH").unwrap_or_default();
        let mut dirs: Vec<PathBuf> = std::env::split_paths(&existing).collect();
        let bin_key = bin_dir.to_string_lossy().to_ascii_lowercase();
        if !dirs.iter().any(|d| d.to_string_lossy().to_ascii_lowercase() == bin_key) {
            dirs.insert(0, bin_dir.to_path_buf());
            if let Ok(joined) = std::env::join_paths(dirs) {
                cmd.env("PATH", joined);
            }
        }
    }
    if let Some(dir) = cwd {
        cmd.current_dir(dir);
    }
    cmd.output()
}

#[cfg(windows)]
fn inspect_docker_container(name: &str) -> (bool, bool, String) {
    match run_docker_command(
        None,
        &["inspect", "-f", "{{.State.Running}}|{{.State.Status}}", name],
    ) {
        Ok(out) if out.status.success() => {
            let text = String::from_utf8_lossy(&out.stdout);
            parse_docker_inspect_running_status(&text)
        }
        _ => (false, false, "未创建".into()),
    }
}

#[cfg(windows)]
fn inspect_local_docker_scrapers(app: &AppHandle, message: String) -> Result<LocalDockerScrapersStatus, String> {
    let stack = scraper_stack_dir(app)?;
    let compose_path = stack.join("docker-compose.yml");
    let env_path = stack.join(".env");
    let token_path = stack.join("amane-data").join("token");
    let amane_token = fs::read_to_string(&token_path)
        .map(|s| s.trim().to_string())
        .unwrap_or_default();
    let env_text = fs::read_to_string(&env_path).unwrap_or_default();
    let configured_proxy = read_configured_proxy_from_env(&env_text);
    let amane_port = read_port_from_env(&env_text, "AMANE_PORT", 18086);
    let meta_tube_port = read_port_from_env(&env_text, "METATUBE_PORT", 8080);

    let mut status = LocalDockerScrapersStatus {
        docker_installed: false,
        docker_running: false,
        docker_version: String::new(),
        stack_dir: stack.to_string_lossy().to_string(),
        compose_exists: compose_path.is_file(),
        amane_port,
        amane_exists: false,
        amane_running: false,
        amane_status: "未创建".into(),
        amane_url: format!("http://127.0.0.1:{amane_port}/"),
        amane_token_ready: !amane_token.is_empty(),
        amane_token,
        meta_tube_port,
        meta_tube_exists: false,
        meta_tube_running: false,
        meta_tube_status: "未创建".into(),
        meta_tube_url: format!("http://127.0.0.1:{meta_tube_port}/"),
        configured_proxy,
        message,
    };

    let docker_cli_present = matches!(run_docker_command(None, &["--version"]), Ok(ref out) if out.status.success());
    let docker_app_present = find_docker_desktop_in_roots(&discover_docker_install_roots()).is_some();
    if !docker_cli_present {
        if docker_app_present {
            status.docker_installed = true;
            if status.message.is_empty() {
                status.message = "已检测到 Docker Desktop，但后台服务尚未启动；可点击「一键启动 Docker Desktop」。".into();
            }
        } else if status.message.is_empty() {
            status.message = "未检测到 Docker Desktop，请先安装并启动后再一键部署。".into();
        }
        return Ok(status);
    }
    if let Ok(version_out) = run_docker_command(None, &["--version"]) {
        if version_out.status.success() {
            status.docker_version = String::from_utf8_lossy(&version_out.stdout).trim().to_string();
        }
    }
    status.docker_installed = true;

    let info_out = run_docker_command(None, &["info", "--format", "{{.ServerVersion}}"]);
    if !matches!(info_out, Ok(ref out) if out.status.success()) {
        if status.message.is_empty() {
            status.message = "已检测到 Docker Desktop，但后台服务尚未启动；请先打开 Docker Desktop。".into();
        }
        return Ok(status);
    }
    status.docker_running = true;

    let (a_exists, a_run, a_st) = inspect_docker_container("lmm-amane");
    status.amane_exists = a_exists;
    status.amane_running = a_run;
    status.amane_status = a_st;

    let (m_exists, m_run, m_st) = inspect_docker_container("lmm-metatube");
    status.meta_tube_exists = m_exists;
    status.meta_tube_running = m_run;
    status.meta_tube_status = m_st;

    if status.message.is_empty() {
        status.message = if status.amane_running && status.meta_tube_running {
            "Amane 与 MetaTube 容器均在运行中。".into()
        } else if status.compose_exists {
            "已生成本机刮削服务配置，可点击启动或一键安装。".into()
        } else {
            "Docker Desktop 已就绪，可点击「一键安装并接入」部署 Amane 与 MetaTube。".into()
        };
    }

    Ok(status)
}

fn classify_docker_failure_message(prefix: &str, msg: &str, exit_code: i32) -> String {
    let lower = msg.to_ascii_lowercase();
    if lower.contains("is already in use by container") || lower.contains("conflict. the container name") {
        return format!("{prefix}：本机 Docker 已存在同名容器（lmm-amane 或 lmm-metatube），请先在 Docker Desktop 删除旧的手动同名容器后再试。");
    }
    if lower.contains("port is already allocated")
        || lower.contains("ports are not available")
        || lower.contains("address already in use")
        || lower.contains("only one usage of each socket address")
    {
        return format!("{prefix}：端口已被本机其他程序占用，请在上方修改 Amane 或 MetaTube 端口后重试。");
    }
    let clipped: String = msg.trim().chars().take(360).collect();
    if clipped.is_empty() {
        return format!("{prefix}（退出码 {exit_code}）");
    }
    let network_hint = if (lower.contains("timeout")
        || lower.contains("tls")
        || lower.contains("eof")
        || lower.contains("dial tcp")
        || lower.contains("connection refused")
        || lower.contains("context deadline exceeded")
        || lower.contains("failed to resolve reference"))
        && !prefix.contains("ghcr.io")
    {
        "（如拉取 ghcr.io 超时，请确认 Docker Desktop 代理网络或使用「导入离线镜像 (.tar)」）"
    } else {
        ""
    };
    format!("{prefix}{network_hint}：{clipped}")
}

#[cfg(windows)]
fn format_docker_failure(prefix: &str, out: &std::process::Output) -> String {
    let err = String::from_utf8_lossy(&out.stderr).trim().to_string();
    let msg = if err.is_empty() {
        String::from_utf8_lossy(&out.stdout).trim().to_string()
    } else {
        err
    };
    classify_docker_failure_message(prefix, &msg, out.status.code().unwrap_or(-1))
}

#[cfg(windows)]
fn wait_local_http_ready(port: u16, path: &str, timeout: Duration) -> bool {
    let addr = SocketAddr::from(([127, 0, 0, 1], port));
    let deadline = Instant::now() + timeout;
    let request = format!("GET {path} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nConnection: close\r\n\r\n");
    while Instant::now() < deadline {
        if let Ok(mut stream) = TcpStream::connect_timeout(&addr, Duration::from_secs(2)) {
            let _ = stream.set_read_timeout(Some(Duration::from_secs(2)));
            let _ = stream.set_write_timeout(Some(Duration::from_secs(2)));
            if stream.write_all(request.as_bytes()).is_ok() {
                let mut buf = [0u8; 64];
                if let Ok(n) = stream.read(&mut buf) {
                    if is_http_ready_status(&buf[..n]) {
                        return true;
                    }
                }
            }
        }
        thread::sleep(Duration::from_millis(500));
    }
    false
}

#[cfg(windows)]
fn wait_for_local_scrapers_ready(stack: &Path, amane_port: u16, meta_tube_port: u16) -> (bool, bool) {
    let (_, amane_running, _) = inspect_docker_container("lmm-amane");
    let (_, metatube_running, _) = inspect_docker_container("lmm-metatube");
    let amane_ready = if amane_running {
        let token_path = stack.join("amane-data").join("token");
        let deadline = Instant::now() + Duration::from_secs(20);
        while Instant::now() < deadline {
            if let Ok(tok) = fs::read_to_string(&token_path) {
                if !tok.trim().is_empty() {
                    break;
                }
            }
            if !inspect_docker_container("lmm-amane").1 {
                break;
            }
            thread::sleep(Duration::from_millis(500));
        }
        wait_local_http_ready(amane_port, "/api/health", Duration::from_secs(15))
    } else {
        false
    };
    let metatube_ready = if metatube_running {
        wait_local_http_ready(meta_tube_port, "/", Duration::from_secs(8))
    } else {
        false
    };
    (amane_ready, metatube_ready)
}

#[tauri::command]
async fn get_local_docker_scrapers_status(app: AppHandle) -> Result<LocalDockerScrapersStatus, String> {
    ensure_desktop_local_mode(&app)?;
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(move || inspect_local_docker_scrapers(&app, String::new()))
            .await
            .map_err(|error| format!("检测本机 Docker 刮削服务状态异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        Err("仅 Windows 桌面端支持此功能。".into())
    }
}

#[tauri::command]
async fn deploy_local_docker_scrapers(
    app: AppHandle,
    proxy_url: Option<String>,
    pull_latest: Option<bool>,
    amane_port: Option<u16>,
    meta_tube_port: Option<u16>,
) -> Result<LocalDockerScrapersStatus, String> {
    ensure_desktop_local_mode(&app)?;
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(move || {
            let (a_port, m_port) = validate_local_scraper_ports(amane_port, meta_tube_port)?;
            let container_proxy = normalize_container_proxy_url(proxy_url.as_deref().unwrap_or(""))?;
            let version_ok = matches!(run_docker_command(None, &["--version"]), Ok(ref o) if o.status.success());
            if !version_ok {
                return Err("未检测到 Docker Desktop，请先安装 Docker Desktop 后重试。".into());
            }
            let info_ok = matches!(run_docker_command(None, &["info"]), Ok(ref o) if o.status.success());
            if !info_ok {
                return Err("Docker Desktop 未启动，请先打开 Docker Desktop 等待引擎就绪后再试。".into());
            }
            let compose_ok = matches!(run_docker_command(None, &["compose", "version"]), Ok(ref o) if o.status.success());
            if !compose_ok {
                return Err("当前 Docker 缺少 compose v2 插件，请更新 Docker Desktop 后重试。".into());
            }

            let stack = scraper_stack_dir(&app)?;
            fs::create_dir_all(stack.join("amane-data"))
                .map_err(|e| format!("无法创建 Amane 数据目录：{e}"))?;
            fs::create_dir_all(stack.join("metatube-data"))
                .map_err(|e| format!("无法创建 MetaTube 数据目录：{e}"))?;

            fs::write(
                stack.join("docker-compose.yml"),
                render_local_scraper_compose_with_ports(a_port, m_port),
            )
                .map_err(|e| format!("写入 docker-compose.yml 失败：{e}"))?;
            fs::write(
                stack.join(".env"),
                render_local_scraper_env_with_ports(container_proxy.as_deref(), a_port, m_port),
            )
                .map_err(|e| format!("写入 .env 失败：{e}"))?;

            if pull_latest.unwrap_or(false) {
                let pull_out = run_docker_command(Some(&stack), &["compose", "pull"])
                    .map_err(|e| format!("执行 docker compose pull 失败：{e}"))?;
                if !pull_out.status.success() {
                    return Err(format_docker_failure("拉取最新镜像失败", &pull_out));
                }
            }

            let up_out = run_docker_command(Some(&stack), &["compose", "up", "-d"])
                .map_err(|e| format!("执行 docker compose up 失败：{e}"))?;
            if !up_out.status.success() {
                return Err(format_docker_failure("启动刮削容器失败", &up_out));
            }

            let (amane_ready, metatube_ready) = wait_for_local_scrapers_ready(&stack, a_port, m_port);

            let status = inspect_local_docker_scrapers(&app, String::new())?;
            let msg = if status.amane_running && status.meta_tube_running {
                if status.amane_token_ready && amane_ready && metatube_ready {
                    "已一键部署并启动 Amane 与 MetaTube，接口与 Token 均已就绪。".into()
                } else if status.amane_token_ready {
                    "容器已启动并取得 Token，服务仍在预热，将自动尝试回填接入。".into()
                } else {
                    "容器已启动，Amane 正在初始化 Token，请几秒后点「重新检测」。".into()
                }
            } else {
                "部署命令已执行，请确认两个容器均为运行中状态。".into()
            };
            Ok(LocalDockerScrapersStatus { message: msg, ..status })
        })
        .await
        .map_err(|error| format!("部署本机 Docker 刮削服务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        let _ = (proxy_url, pull_latest, amane_port, meta_tube_port);
        Err("仅 Windows 桌面端支持此功能。".into())
    }
}

#[cfg(windows)]
fn docker_desktop_candidates(program_files: Option<&str>, program_files_x86: Option<&str>, local_app_data: Option<&str>) -> Vec<PathBuf> {
    let mut candidates = Vec::new();
    for root in [program_files, program_files_x86].into_iter().flatten() {
        let trimmed = root.trim();
        if !trimmed.is_empty() {
            candidates.push(PathBuf::from(trimmed).join("Docker").join("Docker").join("Docker Desktop.exe"));
        }
    }
    if let Some(local) = local_app_data {
        let trimmed = local.trim();
        if !trimmed.is_empty() {
            candidates.push(PathBuf::from(trimmed).join("Docker").join("Docker Desktop.exe"));
        }
    }
    candidates
}

#[cfg(windows)]
fn find_docker_desktop_executable_in(candidates: &[PathBuf]) -> Option<PathBuf> {
    candidates.iter().find(|path| path.is_file()).cloned()
}

#[tauri::command]
async fn launch_docker_desktop(app: AppHandle) -> Result<String, String> {
    ensure_desktop_local_mode(&app)?;
    #[cfg(windows)]
    {
        let Some(exe) = find_docker_desktop_in_roots(&discover_docker_install_roots()) else {
            return Err("未找到 Docker Desktop.exe（已检查当前安装目录及默认路径），请先安装 Docker Desktop 或从开始菜单手动打开。".into());
        };
        Command::new(&exe)
            .stdin(Stdio::null())
            .stdout(Stdio::null())
            .stderr(Stdio::null())
            .spawn()
            .map_err(|error| format!("启动 Docker Desktop 失败：{error}"))?;
        Ok("正在启动 Docker Desktop，软件将自动等待后台服务就绪。".into())
    }
    #[cfg(not(windows))]
    {
        Err("仅 Windows 桌面端支持启动 Docker Desktop。".into())
    }
}

#[tauri::command]
async fn control_local_docker_scrapers(
    app: AppHandle,
    action: String,
) -> Result<LocalDockerScrapersStatus, String> {
    ensure_desktop_local_mode(&app)?;
    #[cfg(windows)]
    {
        tauri::async_runtime::spawn_blocking(move || {
            let stack = scraper_stack_dir(&app)?;
            if !stack.join("docker-compose.yml").is_file() {
                return Err("尚未生成本机刮削服务配置，请先点击「一键安装并接入」。".into());
            }
            let info_ok = matches!(run_docker_command(None, &["info"]), Ok(ref o) if o.status.success());
            if !info_ok {
                return Err("Docker Desktop 未启动，请先打开 Docker Desktop。".into());
            }
            let (args, label): (&[&str], &str) = match action.as_str() {
                "start" => (&["compose", "up", "-d"], "已启动 Amane 与 MetaTube 容器。"),
                "stop" => (&["compose", "stop"], "已停止 Amane 与 MetaTube 容器。"),
                "restart" => (&["compose", "restart"], "已重启 Amane 与 MetaTube 容器。"),
                "remove" => (&["compose", "down"], "已移除刮削容器（数据目录保留）。"),
                _ => return Err("不支持的 Docker 控制操作。".into()),
            };
            let out = run_docker_command(Some(&stack), args)
                .map_err(|e| format!("执行 Docker 操作失败：{e}"))?;
            if !out.status.success() {
                return Err(format_docker_failure("执行 Docker 操作失败", &out));
            }
            let final_message = if action == "start" || action == "restart" {
                let env_text = fs::read_to_string(stack.join(".env")).unwrap_or_default();
                let a_port = read_port_from_env(&env_text, "AMANE_PORT", 18086);
                let m_port = read_port_from_env(&env_text, "METATUBE_PORT", 8080);
                let (amane_ready, metatube_ready) = wait_for_local_scrapers_ready(&stack, a_port, m_port);
                if amane_ready && metatube_ready {
                    format!("{label} 接口已就绪。")
                } else {
                    format!("{label} 服务仍在预热，可稍后点「重新检测」。")
                }
            } else {
                label.into()
            };
            inspect_local_docker_scrapers(&app, final_message)
        })
        .await
        .map_err(|error| format!("控制本机 Docker 刮削服务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        let _ = action;
        Err("仅 Windows 桌面端支持此功能。".into())
    }
}

#[tauri::command]
async fn load_local_docker_scraper_archive(
    app: AppHandle,
    tar_path: String,
) -> Result<LocalDockerScrapersStatus, String> {
    ensure_desktop_local_mode(&app)?;
    #[cfg(windows)]
    {
        let path = PathBuf::from(tar_path.trim());
        if !app.state::<ApprovedDialogPaths>().is_read_approved(&path) {
            return Err("只能导入通过系统文件选择器选择的镜像归档。".into());
        }
        tauri::async_runtime::spawn_blocking(move || {
            if !path.is_file() {
                return Err("选择的镜像包文件不存在。".into());
            }
            let is_tar = path
                .extension()
                .and_then(|e| e.to_str())
                .is_some_and(|e| e.eq_ignore_ascii_case("tar"));
            if !is_tar {
                return Err("请选择 .tar 格式的 Docker 镜像离线包。".into());
            }
            let info_ok = matches!(run_docker_command(None, &["info"]), Ok(ref o) if o.status.success());
            if !info_ok {
                return Err("Docker Desktop 未启动，请先打开 Docker Desktop。".into());
            }
            let path_str = path.to_string_lossy().to_string();
            let out = run_docker_command(None, &["load", "-i", &path_str])
                .map_err(|e| format!("执行 docker load 失败：{e}"))?;
            if !out.status.success() {
                return Err(format_docker_failure("导入离线镜像失败", &out));
            }
            inspect_local_docker_scrapers(&app, "离线镜像导入成功，可直接点击「一键安装并接入」。".into())
        })
        .await
        .map_err(|error| format!("导入离线镜像任务异常：{error}"))?
    }
    #[cfg(not(windows))]
    {
        let _ = tar_path;
        Err("仅 Windows 桌面端支持此功能。".into())
    }
}

fn init_tray(app: &tauri::App) -> tauri::Result<()> {
    let show = MenuItem::with_id(app, "show", "显示主窗口", true, None::<&str>)?;
    let hide = MenuItem::with_id(app, "hide", "隐藏主窗口", true, None::<&str>)?;
    let quit = MenuItem::with_id(app, "quit", "退出", true, None::<&str>)?;
    let menu = Menu::with_items(app, &[&show, &hide, &quit])?;
    let tray = TrayIconBuilder::new()
        .tooltip("Local Media Manager")
        .menu(&menu)
        .show_menu_on_left_click(false)
        .on_menu_event(|app, event| match event.id.as_ref() {
            "show" => {
                let _ = show_main_window(app.clone());
            }
            "hide" => {
                let _ = hide_main_window(app.clone());
            }
            "quit" => {
                let _ = app.emit("lmm-tray-quit", ());
            }
            _ => {}
        })
        .on_tray_icon_event(|tray, event| {
            if let TrayIconEvent::Click {
                button: MouseButton::Left,
                button_state: MouseButtonState::Up,
                ..
            } = event
            {
                let _ = show_main_window(tray.app_handle().clone());
            }
        });
    if let Some(icon) = app.default_window_icon() {
        tray.icon(icon.clone()).build(app)?;
    } else {
        tray.build(app)?;
    }
    Ok(())
}

#[cfg_attr(mobile, tauri::mobile_entry_point)]
pub fn run() {
    let app = tauri::Builder::default()
        .invoke_handler(tauri::generate_handler![
            bridge_session_token,
            get_client_runtime,
            save_client_runtime,
            get_client_playback,
            save_client_playback,
            close_local_media_manager,
            hide_main_window,
            show_main_window,
            open_media,
            choose_directory,
            choose_file,
            choose_save_file,
            write_download_file,
            choose_image_file,
            read_image_file,
            open_directory_local,
            reveal_file_local,
            open_url_local,
            open_amane_web_window,
            get_local_docker_scrapers_status,
            launch_docker_desktop,
            deploy_local_docker_scrapers,
            control_local_docker_scrapers,
            load_local_docker_scraper_archive
        ])
        .setup(|app| {
            let _ = clear_remote_auth_secrets(app.handle());
            let test_mode = std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1");
            if test_mode {
                if let Some(window) = app.get_webview_window("main") {
                    let _ = window.set_title("Local Media Manager [Docker Test]");
                }
            }
            app.manage(MainWindowGeometry(Mutex::new(None)));
            restore_and_track_main_window(app, test_mode);
            app.manage(BridgeProcess(Mutex::new(None)));
            app.manage(BridgeSessionToken(Mutex::new(String::new())));
            app.manage(BridgeLifecycle(Mutex::new(())));
            app.manage(BridgeJobObject::create());
            app.manage(ApprovedDialogPaths::default());
            // Always create the system tray icon in both Local and Remote modes so
            // minimizing/closing to tray can always be restored or exited cleanly.
            init_tray(app)?;

            // A configured remote Server owns its own workers and database. In that mode
            // the desktop shell must not start the bundled Bridge or Migration process.
            let runtime = read_runtime(&app.handle());
            let remote = runtime.server_mode.eq_ignore_ascii_case("Remote")
                || std::env::var("LMM_REMOTE_SERVER_URL")
                    .ok()
                    .filter(|value| !value.trim().is_empty())
                    .is_some();
            if remote {
                println!("ClientRuntime mode=Remote ServerUrl={}", runtime.server_url);
                return Ok(());
            }
            #[cfg(windows)]
            if !test_mode {
                let missing_vc = check_missing_vc_dlls(&system32_dir());
                if !missing_vc.is_empty() {
                    let message = format!(
                        "本机缺少 Microsoft Visual C++ 2015-2022 运行库 (x64) 组件（{}），本地媒体服务无法启动。\n\n请下载并安装 vc_redist.x64.exe 后重新打开本软件。",
                        missing_vc.join("、")
                    );
                    VC_RUNTIME_DIALOG_SHOWN.store(true, std::sync::atomic::Ordering::SeqCst);
                    show_windows_error_dialog(
                        "缺少运行环境 - Local Media Manager",
                        &message,
                        Some("https://aka.ms/vs/17/release/vc_redist.x64.exe"),
                    );
                    return Err(message.into());
                }
            }
            match bridge_port_state() {
                BridgePortState::Available => {}
                BridgePortState::LocalMediaManager => {
                    return Err("检测到另一个 Local Media Manager Bridge 正在使用端口 47831。请先退出已有程序或结束残留进程。".into());
                }
                BridgePortState::UnknownService => {
                    return Err("端口 47831 已被其他程序占用，Local Media Manager 无法安全启动。".into());
                }
            }
            let process = app.state::<BridgeProcess>();
            let token_state = app.state::<BridgeSessionToken>();
            let job = app.state::<BridgeJobObject>();
            let data_root = match data_root(&app.handle()) {
                Ok(root) => root,
                Err(error) => return Err(error.into()),
            };
            if let Err(error) = ensure_data_root(&data_root) {
                return Err(error.into());
            }
            if let Err(error) = run_local_migration(&app.handle(), &data_root) {
                return Err(error.into());
            }
            let (child, token) = match spawn_local_bridge(&app.handle(), &data_root) {
                Ok(value) => value,
                Err(error) => return Err(error.into()),
            };
            job.assign(&child);
            *process.0.lock().unwrap_or_else(|poison| poison.into_inner()) = Some(child);
            *token_state.0.lock().unwrap_or_else(|poison| poison.into_inner()) = token;
            Ok(())
        })
        .build(tauri::generate_context!());

    let app = match app {
        Ok(app) => app,
        Err(error) => {
            #[cfg(windows)]
            {
                let test_mode = std::env::var("LMM_DESKTOP_TEST_MODE").ok().as_deref() == Some("1");
                if !test_mode && !VC_RUNTIME_DIALOG_SHOWN.load(std::sync::atomic::Ordering::SeqCst) {
                    show_windows_error_dialog(
                        "启动失败 - Local Media Manager",
                        &format!("Local Media Manager 启动初始化失败：\n\n{error}"),
                        None,
                    );
                }
            }
            eprintln!("failed to build Local Media Manager: {error}");
            std::process::exit(1);
        }
    };

    app.run(|handle, event| {
        if matches!(event, RunEvent::Exit | RunEvent::ExitRequested { .. }) {
            flush_main_window_state(handle);
            if let Some(process) = handle.try_state::<BridgeProcess>() {
                let token = handle.try_state::<BridgeSessionToken>();
                stop_managed_bridge(&process, token.as_deref());
            }
        }
    });
}

#[cfg(test)]
mod tests {
    use super::{
        ApprovedDialogPaths, MainWindowState, bridge_migration_args, build_binary_candidates,
        check_missing_vc_dlls,
        clamp_window_state_to_monitors, classify_docker_failure_message, collect_docker_install_roots,
        compute_default_window_size, decode_percent_utf8, docker_install_root_from_cli,
        find_docker_cli_in_roots, find_docker_desktop_in_roots, is_http_ready_status,
        is_local_media_manager_health, migration_args_for_data_root, normalize_container_proxy_url,
        normalize_media_extension, parse_docker_inspect_running_status, parse_reg_query_value,
        read_configured_proxy_from_env, read_port_from_env, render_local_scraper_compose,
        render_local_scraper_compose_with_ports, render_local_scraper_env,
        render_local_scraper_env_with_ports, rotate_log, validate_local_scraper_ports,
    };
    #[cfg(windows)]
    use super::{expand_player_arguments, format_reveal_argument, remote_player_arguments};
    use std::{
        fs::{self, OpenOptions},
        path::{Path, PathBuf},
    };
    use uuid::Uuid;

    #[test]
    fn approved_dialog_paths_block_arbitrary_read_write_and_allow_selected_paths() {
        let approved = ApprovedDialogPaths::default();
        let read_file = Path::new("C:\\Users\\Alice\\Pictures\\poster.jpg");
        let write_file = Path::new("C:\\Users\\Alice\\Downloads\\report.csv");
        let unapproved = Path::new("C:\\Windows\\System32\\drivers\\etc\\hosts");

        assert!(!approved.is_read_approved(read_file));
        assert!(!approved.is_write_approved(write_file));
        assert!(!approved.is_read_approved(unapproved));

        approved.approve_read(read_file);
        approved.approve_write(write_file);

        assert!(approved.is_read_approved(Path::new("C:/Users/Alice/Pictures/poster.jpg")));
        assert!(!approved.is_write_approved(read_file));
        assert!(approved.is_write_approved(write_file));
        assert!(!approved.is_read_approved(write_file));
        assert!(!approved.is_read_approved(unapproved));
    }

    #[cfg(windows)]
    #[test]
    fn reveal_argument_quotes_paths_containing_spaces_and_commas() {
        let arg = format_reveal_argument(Path::new("D:\\Media Library\\SONE, 001\\video 1.mp4"));
        assert_eq!(arg, "/select,\"D:\\Media Library\\SONE, 001\\video 1.mp4\"");
    }

    #[test]
    fn release_binary_candidates_exclude_debug_source_paths() {
        let res = PathBuf::from("C:\\Program Files\\LMM\\resources");
        let release = build_binary_candidates(None, Some(res.clone()), false, "bridge", "LocalMediaManager.Bridge.exe");
        assert!(release.iter().all(|p| p.starts_with(&res)));
        assert!(!release.iter().any(|p| p.to_string_lossy().contains("bin\\Debug")));

        let debug = build_binary_candidates(None, Some(res), true, "bridge", "LocalMediaManager.Bridge.exe");
        assert!(debug.iter().any(|p| p.to_string_lossy().ends_with("LocalMediaManager.Bridge.exe") && p.to_string_lossy().contains("Debug")));
    }

    #[test]
    fn media_extension_normalization_enforces_safe_dot_prefix() {
        assert_eq!(normalize_media_extension("mp4"), ".mp4");
        assert_eq!(normalize_media_extension(".MKV"), ".mkv");
        assert_eq!(normalize_media_extension("..ts"), ".ts");
        assert_eq!(normalize_media_extension(""), ".mp4");
        assert_eq!(normalize_media_extension("mp4 & calc"), ".mp4");
    }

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
        assert!(is_local_media_manager_health(
            b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n\r\n{\"product\":\"Local Media Manager\",\"status\":\"ok\"}"
        ));
        assert!(!is_local_media_manager_health(
            b"HTTP/1.1 200 OK\r\n\r\n{\"product\":\"Other Service\",\"status\":\"ok\"}"
        ));
        assert!(!is_local_media_manager_health(
            b"HTTP/1.1 503 Service Unavailable\r\n\r\n{\"product\":\"Local Media Manager\",\"status\":\"ok\"}"
        ));
    }

    #[test]
    fn percent_decoding_preserves_utf8_windows_paths() {
        let decoded = decode_percent_utf8("C%3A%5CUsers%5C%E5%AF%BC%E5%87%BA%20report.csv").unwrap();
        assert_eq!(decoded, "C:\\Users\\导出 report.csv");
    }

    #[cfg(windows)]
    #[test]
    fn associated_player_command_keeps_local_arguments_but_drops_local_origin_for_remote_urls() {
        let url = "https://192.168.3.17:47931/api/videos/1/stream?ticket=example";
        let template = ["/play", "%1", "/sopenfrom", "WndExplr", "/sstartfrom", "LocalFile"].map(str::to_string);
        assert_eq!(expand_player_arguments(&template, url, true), ["/play", url]);
        let file = "C:\\media\\probe.mp4";
        assert_eq!(
            expand_player_arguments(&template, file, false),
            ["/play", file, "/sopenfrom", "WndExplr", "/sstartfrom", "LocalFile"]
        );
    }

    #[cfg(windows)]
    #[test]
    fn remote_player_arguments_wrap_xmp_in_thunder_scheme_and_pass_relay_url_to_standard_players() {
        let relay_url = "http://127.0.0.1:9/stream/0123456789abcdef0123456789abcdef/lmm-01234567.mp4";
        let xmp_args = remote_player_arguments(
            Path::new(r"D:\软件\迅雷影音\Xmp\Program\Xmp.exe"),
            ".mp4",
            relay_url,
            true,
        );
        assert_eq!(xmp_args, vec![super::playback_relay::encode_thunder_url(relay_url)]);

        let wmp_args = remote_player_arguments(
            Path::new(r"C:\Program Files\Windows Media Player\wmplayer.exe"),
            ".mp4",
            relay_url,
            false,
        );
        assert_eq!(wmp_args, vec![relay_url.to_string()]);

        let pot_args = remote_player_arguments(
            Path::new(r"C:\Program Files\DAUM\PotPlayer\PotPlayerMini64.exe"),
            ".mp4",
            relay_url,
            false,
        );
        assert_eq!(pot_args, vec![relay_url.to_string()]);
    }

    #[test]
    fn migration_args_select_init_for_missing_or_empty_db_and_upgrade_for_existing_db() {
        let root: PathBuf = std::env::temp_dir().join(format!("lmm-mig-args-{}", Uuid::new_v4()));
        fs::create_dir_all(root.join("data")).unwrap();

        assert_eq!(migration_args_for_data_root(&root), ["init"]);

        let db = root.join("data").join("LocalMediaManager.db");
        OpenOptions::new().create(true).write(true).open(&db).unwrap();
        assert_eq!(migration_args_for_data_root(&root), ["init"]);

        fs::write(&db, b"SQLite format 3\0").unwrap();
        assert_eq!(
            migration_args_for_data_root(&root),
            ["upgrade", "--confirm", "--skip-backup-when-up-to-date"]
        );

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn bridge_migration_args_prepend_flag_for_init_and_upgrade() {
        let root: PathBuf = std::env::temp_dir().join(format!("lmm-bridge-mig-args-{}", Uuid::new_v4()));
        fs::create_dir_all(root.join("data")).unwrap();

        assert_eq!(bridge_migration_args(&root), vec!["--migration", "init"]);

        let db = root.join("data").join("LocalMediaManager.db");
        OpenOptions::new().create(true).write(true).open(&db).unwrap();
        assert_eq!(bridge_migration_args(&root), vec!["--migration", "init"]);

        fs::write(&db, b"SQLite format 3\0").unwrap();
        assert_eq!(
            bridge_migration_args(&root),
            vec!["--migration", "upgrade", "--confirm", "--skip-backup-when-up-to-date"]
        );

        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn missing_vc_dll_check_reports_only_absent_required_libraries() {
        let root: PathBuf = std::env::temp_dir().join(format!("lmm-vc-test-{}", Uuid::new_v4()));
        fs::create_dir_all(&root).unwrap();
        assert_eq!(
            check_missing_vc_dlls(&root),
            vec!["vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll"]
        );
        fs::write(root.join("vcruntime140.dll"), b"mz").unwrap();
        fs::write(root.join("msvcp140.dll"), b"mz").unwrap();
        assert_eq!(check_missing_vc_dlls(&root), vec!["vcruntime140_1.dll"]);
        fs::write(root.join("vcruntime140_1.dll"), b"mz").unwrap();
        assert!(check_missing_vc_dlls(&root).is_empty());
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn container_proxy_url_normalizes_loopback_and_rejects_socks5() {
        assert_eq!(normalize_container_proxy_url("   ").unwrap(), None);
        assert_eq!(
            normalize_container_proxy_url("http://127.0.0.1:7890").unwrap().as_deref(),
            Some("http://host.docker.internal:7890")
        );
        assert_eq!(
            normalize_container_proxy_url("HTTPS://localhost:7891/").unwrap().as_deref(),
            Some("https://host.docker.internal:7891/")
        );
        assert_eq!(
            normalize_container_proxy_url("http://192.168.1.50:7890").unwrap().as_deref(),
            Some("http://192.168.1.50:7890")
        );
        assert!(normalize_container_proxy_url("socks5://127.0.0.1:7890").is_err());
        assert!(normalize_container_proxy_url("127.0.0.1:7890").is_err());
    }

    #[test]
    fn scraper_compose_and_env_rendering_include_amane_metatube_and_proxy() {
        let compose = render_local_scraper_compose();
        assert!(compose.contains("ghcr.io/sqzw-x/amane:latest"));
        assert!(compose.contains("ghcr.io/metatube-community/metatube-server:latest"));
        assert!(compose.contains("127.0.0.1:18086:8000"));
        assert!(compose.contains("127.0.0.1:8080:8080"));
        assert!(compose.contains("host.docker.internal:host-gateway"));

        let env = render_local_scraper_env(Some("http://host.docker.internal:7890"));
        assert_eq!(env, "SCRAPER_PROXY=http://host.docker.internal:7890\n");
        assert_eq!(
            read_configured_proxy_from_env(&env),
            "http://host.docker.internal:7890"
        );
        assert_eq!(read_configured_proxy_from_env("SCRAPER_PROXY=\n"), "");
    }

    #[cfg(windows)]
    #[test]
    fn docker_desktop_executable_lookup_finds_installed_binary() {
        let root: PathBuf = std::env::temp_dir().join(format!("lmm-docker-bin-{}", Uuid::new_v4()));
        let pf = root.join("Program Files");
        let exe = pf.join("Docker").join("Docker").join("Docker Desktop.exe");
        fs::create_dir_all(exe.parent().unwrap()).unwrap();
        fs::write(&exe, b"mz").unwrap();

        let candidates = super::docker_desktop_candidates(
            Some(pf.to_string_lossy().as_ref()),
            None,
            None,
        );
        assert_eq!(super::find_docker_desktop_executable_in(&candidates), Some(exe));

        let empty_candidates = super::docker_desktop_candidates(
            Some(root.join("Missing").to_string_lossy().as_ref()),
            None,
            None,
        );
        assert_eq!(super::find_docker_desktop_executable_in(&empty_candidates), None);
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn docker_inspect_running_status_parses_states() {
        assert_eq!(
            parse_docker_inspect_running_status("true|running"),
            (true, true, "running".to_string())
        );
        assert_eq!(
            parse_docker_inspect_running_status("false|exited"),
            (true, false, "exited".to_string())
        );
        assert_eq!(
            parse_docker_inspect_running_status(""),
            (false, false, "未创建".to_string())
        );
    }

    #[test]
    fn scraper_port_validation_and_custom_port_rendering_work_and_keep_legacy_env_compat() {
        assert_eq!(validate_local_scraper_ports(None, None).unwrap(), (18086, 8080));
        assert_eq!(validate_local_scraper_ports(Some(28086), Some(28080)).unwrap(), (28086, 28080));
        assert!(validate_local_scraper_ports(Some(80), Some(8080)).is_err());
        assert!(validate_local_scraper_ports(Some(18086), Some(443)).is_err());
        assert!(validate_local_scraper_ports(Some(18086), Some(18086)).is_err());

        let compose = render_local_scraper_compose_with_ports(28086, 28080);
        assert!(compose.contains("\"127.0.0.1:28086:8000\""));
        assert!(compose.contains("\"127.0.0.1:28080:8080\""));

        let env = render_local_scraper_env_with_ports(Some("http://host.docker.internal:7890"), 28086, 28080);
        assert_eq!(read_port_from_env(&env, "AMANE_PORT", 18086), 28086);
        assert_eq!(read_port_from_env(&env, "METATUBE_PORT", 8080), 28080);
        assert_eq!(read_configured_proxy_from_env(&env), "http://host.docker.internal:7890");
        // Legacy .env without port variables still falls back cleanly.
        assert_eq!(read_port_from_env("SCRAPER_PROXY=\n", "AMANE_PORT", 18086), 18086);
        assert_eq!(read_port_from_env("SCRAPER_PROXY=\nAMANE_PORT=80\n", "AMANE_PORT", 18086), 18086);
    }

    #[test]
    fn http_ready_status_accepts_sub_500_responses_and_rejects_server_errors() {
        assert!(is_http_ready_status(b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n"));
        assert!(is_http_ready_status(b"HTTP/1.1 404 Not Found\r\n\r\n"));
        assert!(!is_http_ready_status(b"HTTP/1.1 502 Bad Gateway\r\n\r\n"));
        assert!(!is_http_ready_status(b"HTTP/1.1 503 Service Unavailable\r\n\r\n"));
        assert!(!is_http_ready_status(b"NOT_HTTP"));
        assert!(!is_http_ready_status(b""));
    }

    #[test]
    fn registry_and_custom_docker_install_root_discovery_finds_custom_paths() {
        let reg_stdout = concat!(
            "\r\n",
            "HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Docker Desktop\r\n",
            "    InstallLocationExtra    REG_SZ    C:\\WrongPath\r\n",
            "    InstallLocation    REG_SZ    E:\\Docker\\Docker Desktop Custom\r\n",
        );
        assert_eq!(
            parse_reg_query_value(reg_stdout, "InstallLocation").as_deref(),
            Some("E:\\Docker\\Docker Desktop Custom")
        );
        assert_eq!(parse_reg_query_value(reg_stdout, "Missing"), None);

        let root: PathBuf = std::env::temp_dir().join(format!("lmm-custom-docker-{}", Uuid::new_v4()));
        let custom_install = root.join("DockerDesktop");
        let desktop_exe = custom_install.join("Docker Desktop.exe");
        let cli_exe = custom_install.join("resources").join("bin").join("docker.exe");
        fs::create_dir_all(cli_exe.parent().unwrap()).unwrap();
        fs::write(&desktop_exe, b"mz").unwrap();
        fs::write(&cli_exe, b"mz").unwrap();

        assert_eq!(docker_install_root_from_cli(&cli_exe), Some(custom_install.clone()));
        let roots = collect_docker_install_roots(
            Some(&cli_exe),
            &[custom_install.to_string_lossy().to_string()],
            Some("C:\\Program Files"),
            None,
            None,
        );
        assert_eq!(find_docker_desktop_in_roots(&roots), Some(desktop_exe));
        assert_eq!(find_docker_cli_in_roots(&roots), Some(cli_exe));
        fs::remove_dir_all(root).unwrap();
    }

    #[test]
    fn docker_failure_classification_highlights_conflicts_ports_and_network_timeouts() {
        let name_conflict = classify_docker_failure_message(
            "启动刮削容器失败",
            "Error response from daemon: Conflict. The container name \"/lmm-amane\" is already in use by container abc.",
            1,
        );
        assert!(name_conflict.contains("同名容器"));

        let port_busy = classify_docker_failure_message(
            "启动刮削容器失败",
            "Bind for 127.0.0.1:8080 failed: port is already allocated",
            1,
        );
        assert!(port_busy.contains("端口已被本机其他程序占用"));

        let pull_timeout = classify_docker_failure_message(
            "启动刮削容器失败",
            "Head \"https://ghcr.io/v2/sqzw-x/amane/manifests/latest\": dial tcp 1.2.3.4:443: i/o timeout",
            1,
        );
        assert!(pull_timeout.contains("导入离线镜像"));
        assert!(pull_timeout.contains("ghcr.io"));
    }

    #[test]
    fn compute_default_window_size_scales_cleanly_across_resolutions_and_dpi() {
        // 1920x1040 @ 100% DPI -> capped comfortable widescreen ~1520x894
        assert_eq!(compute_default_window_size(1920.0, 1040.0), (1520.0, 894.0));
        // 2560x1400 @ 100% DPI -> capped cleanly at 1520x940
        assert_eq!(compute_default_window_size(2560.0, 1400.0), (1520.0, 940.0));
        // 1920x1040 @ 125% DPI (1536x832 logical)
        assert_eq!(compute_default_window_size(1536.0, 832.0), (1290.0, 716.0));
        // 1920x1040 @ 150% DPI (1280x693 logical)
        assert_eq!(compute_default_window_size(1280.0, 693.0), (1075.0, 600.0));
        // 1366x728 @ 100% DPI
        let (w_hd, h_hd) = compute_default_window_size(1366.0, 728.0);
        assert!(w_hd >= 900.0 && w_hd <= 1366.0 * 0.94);
        assert!(h_hd >= 600.0 && h_hd <= 728.0 * 0.92);
    }

    #[test]
    fn clamp_window_state_keeps_offscreen_window_visible_on_monitor() {
        let monitors = [(0.0, 0.0, 1536.0, 832.0)];
        let offscreen = MainWindowState {
            width: 1900.0,
            height: 1100.0,
            x: Some(-500.0),
            y: Some(2000.0),
            maximized: false,
        };
        let clamped = clamp_window_state_to_monitors(&offscreen, &monitors);
        assert!(clamped.width <= (1536.0_f64 * 0.98).round());
        assert!(clamped.height <= (832.0_f64 * 0.98).round());
        assert!(clamped.x.unwrap() >= 0.0 && clamped.x.unwrap() + clamped.width <= 1536.0);
        assert!(clamped.y.unwrap() >= 0.0 && clamped.y.unwrap() + clamped.height <= 832.0);
    }

    #[test]
    fn clamp_window_state_preserves_maximized_and_valid_multi_monitor_bounds() {
        let monitors = [(0.0, 0.0, 1920.0, 1040.0), (1920.0, 0.0, 1440.0, 860.0)];
        let saved = MainWindowState {
            width: 1280.0,
            height: 760.0,
            x: Some(1980.0),
            y: Some(40.0),
            maximized: true,
        };
        let clamped = clamp_window_state_to_monitors(&saved, &monitors);
        assert_eq!(clamped.width, 1280.0);
        assert_eq!(clamped.height, 760.0);
        assert_eq!(clamped.x, Some(1980.0));
        assert_eq!(clamped.y, Some(40.0));
        assert!(clamped.maximized);
    }

    #[test]
    fn validate_http_url_accepts_lan_http_and_rejects_bad_schemes() {
        assert!(crate::validate_http_url("http://192.168.10.21:18086/").is_ok());
        assert!(crate::validate_http_url("https://amane.local/app").is_ok());
        assert!(crate::validate_http_url("ftp://192.168.10.21").is_err());
        assert!(crate::validate_http_url("javascript:alert(1)").is_err());
        assert!(crate::validate_http_url("http://user:pass@192.168.10.21:18086/").is_err());
    }

    #[test]
    fn build_amane_autologin_script_escapes_token_safely_and_skips_empty() {
        assert!(crate::build_amane_autologin_script("   ").is_empty());
        let script = crate::build_amane_autologin_script("abc\"def\\ghi");
        assert!(script.contains("__lmm_amane_autologin"));
        assert!(script.contains("XMLHttpRequest"));
        assert!(script.contains("/api/system/desktop"));
        assert!(script.contains("\"abc\\\"def\\\\ghi\""));
    }
}
