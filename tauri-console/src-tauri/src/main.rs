#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::{env, fs, path::PathBuf};

const PLUGIN: &str = "IfYouGazeLongIntoAbyss3";

fn discovery_paths() -> Vec<PathBuf> {
    let mut paths = Vec::new();
    if let Some(dir) = env::var_os("APPDATA") {
        paths.push(PathBuf::from(dir).join(PLUGIN));
    }
    let game = env::var_os("DOTABYSS_GAME_DIR")
        .map(PathBuf::from)
        .or_else(|| {
            env::var_os("USERPROFILE").map(|dir| PathBuf::from(dir).join("Apps/dotabyss_x_cl"))
        });
    if let Some(dir) = game {
        paths.push(dir.join("BepInEx/plugins").join(PLUGIN));
    }
    paths
}

fn read_ports(paths: &[PathBuf]) -> Vec<u16> {
    let mut ports = Vec::new();
    for dir in paths {
        if let Ok(raw) = fs::read_to_string(dir.join("api-port.txt")) {
            if let Ok(port) = raw.trim_start_matches('\u{feff}').trim().parse::<u16>() {
                if port != 0 && !ports.contains(&port) {
                    ports.push(port);
                }
            }
        }
    }
    ports
}

#[tauri::command]
fn api_ports() -> Vec<u16> {
    read_ports(&discovery_paths())
}

#[cfg(windows)]
mod glass;

#[tauri::command]
fn set_glass(
    window: tauri::WebviewWindow,
    blur: u8,
    map_blur: u8,
    bounds: [i32; 4],
) -> Result<(), String> {
    #[cfg(windows)]
    {
        let hwnd = window.hwnd().map_err(|e| e.to_string())?.0 as usize;
        window
            .run_on_main_thread(move || glass::update(hwnd, blur, map_blur, bounds))
            .map_err(|e| e.to_string())?;
    }
    Ok(())
}

fn main() {
    tauri::Builder::default()
        .invoke_handler(tauri::generate_handler![api_ports, set_glass])
        .run(tauri::generate_context!())
        .expect("Unable to start the IYGLIA 3 console");
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn port_file_accepts_bom_and_rejects_invalid_ports() {
        let dir = env::temp_dir().join(format!("iyglia3-ports-{}", std::process::id()));
        fs::create_dir_all(&dir).unwrap();
        let path = dir.join("api-port.txt");
        for v in ["0", "65536", "not a number"] {
            fs::write(&path, v).unwrap();
            assert!(read_ports(std::slice::from_ref(&dir)).is_empty());
        }
        fs::write(&path, "\u{feff} 51000\r\n").unwrap();
        assert_eq!(read_ports(&[dir.clone(), dir.clone()]), [51000]);
        fs::remove_file(path).unwrap();
        fs::remove_dir(dir).unwrap();
    }
}
