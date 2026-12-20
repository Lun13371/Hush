#![windows_subsystem = "windows"]

use std::{env, ffi::OsString, fs, io::Cursor, os::windows::process::CommandExt, path::{Path, PathBuf}, process::Command};
use zip::ZipArchive;

const CREATE_NO_WINDOW: u32 = 0x0800_0000;
const RUNTIME_URL: &str = "https://dotnet.microsoft.com/download/dotnet/10.0";
const PAYLOAD: &[u8] = include_bytes!(env!("HUSH_PAYLOAD"));

fn version_ok() -> bool {
    let mut candidates = vec![PathBuf::from("dotnet")];
    if let Some(root) = env::var_os("ProgramFiles") {
        candidates.push(Path::new(&root).join("dotnet").join("dotnet.exe"));
    }
    for candidate in candidates {
        let output = Command::new(&candidate).args(["--list-runtimes"]).creation_flags(CREATE_NO_WINDOW).output();
        if let Ok(output) = output {
            if String::from_utf8_lossy(&output.stdout).contains("Microsoft.WindowsDesktop.App 10.") {
                return true;
            }
        }
    }
    false
}

unsafe fn message(text: &str, title: &str, buttons: u32) -> i32 {
    use std::os::windows::ffi::OsStrExt;
    use windows_sys::Win32::UI::WindowsAndMessaging::MessageBoxW;
    let wide = |v: &str| std::ffi::OsStr::new(v).encode_wide().chain(Some(0)).collect::<Vec<_>>();
    let text = wide(text); let title = wide(title);
    MessageBoxW(std::ptr::null_mut(), text.as_ptr(), title.as_ptr(), buttons)
}

fn ensure_payload(folder: &Path) -> Result<PathBuf, String> {
    let core = folder.join("HushCore.dll");
    let marker = folder.join("ready.txt");
    if core.exists() && marker.exists() { return Ok(core); }
    fs::create_dir_all(folder).map_err(|e| format!("Не удалось создать папку Hush: {e}"))?;
    let mut archive = ZipArchive::new(Cursor::new(PAYLOAD)).map_err(|e| format!("Повреждён встроенный payload: {e}"))?;
    for i in 0..archive.len() {
        let mut entry = archive.by_index(i).map_err(|e| e.to_string())?;
        let name = entry.name().replace('/', "\\");
        if name.contains("..") || Path::new(&name).is_absolute() { return Err("Недопустимый путь внутри payload".into()); }
        let path = folder.join(&name);
        if let Some(parent) = path.parent() { fs::create_dir_all(parent).map_err(|e| e.to_string())?; }
        let temp = path.with_extension("tmp");
        let mut output = fs::File::create(&temp).map_err(|e| e.to_string())?;
        std::io::copy(&mut entry, &mut output).map_err(|e| e.to_string())?;
        drop(output);
        fs::rename(&temp, &path).or_else(|_| { fs::remove_file(&path).ok(); fs::rename(&temp, &path) }).map_err(|e| e.to_string())?;
    }
    if core.exists() {
        fs::write(&marker, "ok").map_err(|e| e.to_string())?;
        Ok(core)
    } else {
        Err("HushCore.dll не найден во встроенном payload".into())
    }
}

fn main() {
    let folder = env::temp_dir().join("HushRuntime").join("1.1.0");
    if !version_ok() {
        let result = unsafe { message("Для Hush нужен .NET 10 Desktop Runtime.\n\nНажать OK, чтобы открыть официальную страницу Microsoft?", "Hush", 0x0000_0040 | 0x0000_0001) };
        if result == 1 { let _ = Command::new("rundll32").args(["url.dll,FileProtocolHandler", RUNTIME_URL]).creation_flags(CREATE_NO_WINDOW).spawn(); }
        return;
    }
    let core = match ensure_payload(&folder) {
        Ok(path) => path,
        Err(error) => { unsafe { message(&format!("Hush не удалось подготовить файлы:\n\n{error}"), "Hush", 0x0000_0010); } return; }
    };
    let args: Vec<OsString> = env::args_os().skip(1).collect();
    let mut command = Command::new("dotnet");
    command.arg(core).args(args).creation_flags(CREATE_NO_WINDOW);
    let _ = command.spawn();
}
