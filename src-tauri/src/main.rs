#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::{
    env, fs,
    io::{self, BufRead, BufReader},
    path::{Path, PathBuf},
    process::{Child, Command, Stdio},
    sync::mpsc::{self, Receiver, TryRecvError},
    thread,
    time::{Duration, Instant},
};
use tauri::{
    webview::{DownloadEvent, NewWindowResponse},
    AppHandle, Manager, RunEvent, Url, WebviewUrl, WebviewWindowBuilder,
};
use tauri_plugin_dialog::{DialogExt, MessageDialogKind};

const TITLE: &str = "微信聊天归档";
const POLL: Duration = Duration::from_millis(50);

fn main() {
    let (stop, stopping) = mpsc::channel();
    tauri::Builder::default()
        .plugin(tauri_plugin_single_instance::init(|app, _, _| {
            if let Some(window) = app.get_webview_window("main") {
                if let Err(error) = window.unminimize().and_then(|_| window.set_focus()) {
                    eprintln!("无法激活归档窗口：{error}");
                }
            }
        }))
        .plugin(tauri_plugin_dialog::init())
        .setup(move |app| {
            let app = app.handle().clone();
            thread::spawn(move || {
                if let Err(error) = run(&app, &stopping) {
                    if !stopping_now(&stopping) {
                        let exit = app.clone();
                        show_error(&app, error, move || exit.exit(1));
                    }
                }
            });
            Ok(())
        })
        .build(tauri::generate_context!())
        .expect("无法初始化微信聊天归档应用")
        .run(move |_, event| {
            if matches!(event, RunEvent::Exit) {
                let _ = stop.send(());
            }
        });
}

fn run(app: &AppHandle, stopping: &Receiver<()>) -> Result<(), String> {
    let exe = env::current_exe().map_err(|e| format!("无法定位桌面应用：{e}"))?;
    let preference = app
        .path()
        .app_config_dir()
        .map_err(|e| format!("无法定位应用配置目录：{e}"))?
        .join("archive-path");
    let Some((archive, remember)) = select_archive(app, &exe, &preference)? else {
        app.exit(0);
        return Ok(());
    };
    if stopping_now(stopping) {
        return Ok(());
    }

    let mut sidecar = Sidecar::start(&exe, &archive)?;
    let Some(url) = sidecar.ready(stopping)? else {
        return Ok(());
    };
    if remember {
        if let Err(error) = remember_archive(&preference, &archive) {
            show_error(
                app,
                format!("本次可以使用归档，但无法记住目录：{error}"),
                || {},
            );
        }
    }

    open_window(app, url).map_err(|e| format!("无法打开归档窗口：{e}"))?;

    while matches!(
        stopping.recv_timeout(POLL),
        Err(mpsc::RecvTimeoutError::Timeout)
    ) {
        if let Some(status) = sidecar
            .0
            .try_wait()
            .map_err(|e| format!("无法检查归档服务：{e}"))?
        {
            return Err(format!("归档服务意外退出（{status}）。请重新启动应用。"));
        }
    }
    Ok(())
}

fn stopping_now(stopping: &Receiver<()>) -> bool {
    !matches!(stopping.try_recv(), Err(TryRecvError::Empty))
}

fn show_error(app: &AppHandle, message: String, done: impl FnOnce() + Send + 'static) {
    eprintln!("{message}");
    app.dialog()
        .message(message)
        .title(TITLE)
        .kind(MessageDialogKind::Error)
        .show(move |_| done());
}

fn select_archive(
    app: &AppHandle,
    exe: &Path,
    preference: &Path,
) -> Result<Option<(PathBuf, bool)>, String> {
    let mut args = env::args_os().skip(1);
    let explicit = match (args.next(), args.next(), args.next()) {
        (None, None, None) => env::var_os("Archive__Path"),
        (Some(flag), Some(path), None) if flag == "--archive" => Some(path),
        _ => return Err("用法：wechat-viewer [--archive <归档目录>]".into()),
    };
    if let Some(path) = explicit {
        return validate_archive(PathBuf::from(path)).map(|path| Some((path, false)));
    }

    match fs::read_to_string(preference) {
        Ok(path) if Path::new(&path).join("archive.db").is_file() => {
            return validate_archive(path.into()).map(|path| Some((path, false)));
        }
        Ok(_) => {}
        Err(e) if e.kind() == io::ErrorKind::NotFound => {}
        Err(e) => show_error(app, format!("无法读取上次使用的归档目录：{e}"), || {}),
    }
    let install = install_path(exe);
    if let Some(parent) = install.parent() {
        let data = parent.join("data");
        if data.join("archive.db").is_file() {
            return validate_archive(data).map(|path| Some((path, false)));
        }
    }
    app.dialog()
        .file()
        .set_title("选择包含 archive.db 的微信归档目录")
        .blocking_pick_folder()
        .map(|folder| {
            let path = folder
                .into_path()
                .map_err(|e| format!("无法读取所选目录：{e}"))?;
            validate_archive(path).map(|path| (path, true))
        })
        .transpose()
}

fn install_path(exe: &Path) -> PathBuf {
    #[cfg(target_os = "macos")]
    if let Some(app) = exe
        .ancestors()
        .find(|path| path.extension().is_some_and(|ext| ext == "app"))
    {
        return app.to_owned();
    }
    #[cfg(target_os = "linux")]
    if let Some(image) = env::var_os("APPIMAGE") {
        return image.into();
    }
    exe.to_owned()
}

fn validate_archive(path: PathBuf) -> Result<PathBuf, String> {
    if path.as_os_str().is_empty() {
        return Err("归档目录不能为空。".into());
    }
    let path = std::path::absolute(&path).map_err(|e| format!("无法解析归档目录：{e}"))?;
    if !path.join("archive.db").is_file() {
        return Err(format!(
            "归档目录中没有可访问的 archive.db：{}",
            path.display()
        ));
    }
    Ok(path)
}

fn remember_archive(preference: &Path, archive: &Path) -> io::Result<()> {
    let archive = archive
        .to_str()
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidData, "归档路径不是有效的 UTF-8"))?;
    let parent = preference
        .parent()
        .ok_or_else(|| io::Error::new(io::ErrorKind::InvalidInput, "无应用配置目录"))?;
    fs::create_dir_all(parent)?;
    fs::write(preference, archive)
}

struct Sidecar(Child, Receiver<Result<String, String>>);

impl Sidecar {
    fn start(exe: &Path, archive: &Path) -> Result<Self, String> {
        let binary = exe.with_file_name(format!("wechat-viewer-server{}", env::consts::EXE_SUFFIX));
        let mut command = Command::new(binary);
        command
            .arg("--desktop")
            .arg(archive)
            .stdin(Stdio::piped())
            .stdout(Stdio::piped());
        #[cfg(windows)]
        {
            use std::os::windows::process::CommandExt;
            command.creation_flags(0x08000000); // CREATE_NO_WINDOW
        }
        let mut child = command
            .spawn()
            .map_err(|e| format!("无法启动归档后端：{e}"))?;
        let stdout = child.stdout.take().expect("stdout is piped");
        let (send, ready) = mpsc::channel();
        thread::spawn(move || {
            let line = BufReader::new(stdout)
                .lines()
                .next()
                .ok_or_else(|| "归档后端在就绪前退出，请检查安装和运行环境。".to_string())
                .and_then(|line| line.map_err(|e| format!("无法读取后端状态：{e}")));
            let _ = send.send(line);
        });
        Ok(Self(child, ready))
    }

    fn ready(&self, stopping: &Receiver<()>) -> Result<Option<Url>, String> {
        let deadline = Instant::now() + Duration::from_secs(30);
        while !stopping_now(stopping) {
            match self.1.recv_timeout(POLL) {
                Ok(line) => return ready_url(&line?).map(Some),
                Err(mpsc::RecvTimeoutError::Timeout) if Instant::now() < deadline => {}
                Err(mpsc::RecvTimeoutError::Timeout) => return Err("等待归档服务启动超时。".into()),
                Err(mpsc::RecvTimeoutError::Disconnected) => {
                    return Err("无法读取归档服务的启动状态。".into())
                }
            }
        }
        Ok(None)
    }
}

impl Drop for Sidecar {
    fn drop(&mut self) {
        drop(self.0.stdin.take());
        let deadline = Instant::now() + Duration::from_secs(3);
        loop {
            match self.0.try_wait() {
                Ok(Some(_)) => return,
                Ok(None) if Instant::now() < deadline => thread::sleep(POLL),
                _ => break,
            }
        }
        if let Err(error) = self.0.kill().and_then(|_| self.0.wait()) {
            eprintln!("无法清理归档后端：{error}");
        }
    }
}

fn ready_url(line: &str) -> Result<Url, String> {
    if let Some(error) = line.strip_prefix("WV_ERROR ") {
        return Err(error.into());
    }
    line.strip_prefix("WV_READY ")
        .and_then(|value| Url::parse(value).ok())
        .filter(|url| {
            url.scheme() == "http"
                && url.host_str() == Some("127.0.0.1")
                && url.port().is_some_and(|port| port > 0)
                && url.username().is_empty()
                && url.password().is_none()
                && url.query().is_none()
                && url.fragment().is_none()
                && url.path().strip_prefix("/_desktop/").is_some_and(|token| {
                    token.len() == 64 && token.bytes().all(|byte| byte.is_ascii_hexdigit())
                })
        })
        .ok_or_else(|| "归档后端返回了无效的启动地址。".into())
}

fn open_window(app: &AppHandle, url: Url) -> tauri::Result<()> {
    let origin = url.origin();
    let navigation = origin.clone();
    let links = origin.clone();
    let link_app = app.clone();
    WebviewWindowBuilder::new(app, "main", WebviewUrl::External(url))
        .title(TITLE)
        .inner_size(1180.0, 780.0)
        .incognito(true)
        .on_navigation(move |url| url.origin() == navigation)
        .on_new_window(move |url, _| {
            if url.origin() != links && matches!(url.scheme(), "http" | "https") {
                if let Err(error) = open::that_detached(url.as_str()) {
                    show_error(&link_app, format!("无法在浏览器打开链接：{error}"), || {});
                }
            }
            NewWindowResponse::Deny
        })
        .on_download(move |webview, event| match event {
            DownloadEvent::Requested { url, .. } => {
                url.origin() == origin && url.path().starts_with("/api/media/")
            }
            DownloadEvent::Finished { success: false, .. } => {
                show_error(webview.app_handle(), "下载归档文件失败。".into(), || {});
                true
            }
            _ => true,
        })
        .build()?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn only_accepts_the_sidecar_bootstrap_address() {
        let token = "0123456789abcdef".repeat(4);
        assert!(ready_url(&format!("WV_READY http://127.0.0.1:5080/_desktop/{token}")).is_ok());
        for url in [
            format!("http://localhost:5080/_desktop/{token}"),
            format!("http://127.0.0.1:5080/_desktop/{token}?extra=1"),
            "http://127.0.0.1:5080/_desktop/invalid".into(),
        ] {
            assert!(ready_url(&format!("WV_READY {url}")).is_err());
        }
    }
}
