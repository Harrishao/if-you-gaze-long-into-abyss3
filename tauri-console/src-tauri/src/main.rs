#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use serde::{Deserialize, Serialize};
use std::{
    env, fs,
    path::{Path, PathBuf},
    sync::{
        atomic::{AtomicBool, AtomicU64, Ordering},
        Arc, Mutex,
    },
    thread,
    time::Duration,
};
use tauri::{Manager, Monitor, PhysicalPosition, PhysicalSize, WindowEvent};

const PLUGIN: &str = "IfYouGazeLongIntoAbyss3";
const WINDOW_STATE_FILE: &str = "console-window.json";
const DEFAULT_WIDTH_RATIO: f64 = 0.33;
const MIN_LOGICAL_WIDTH: f64 = 580.0;
const MIN_LOGICAL_HEIGHT: f64 = 560.0;
const SAVE_DEBOUNCE_MS: u64 = 450;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
struct WindowGeometry {
    x: i32,
    y: i32,
    width: u32,
    height: u32,
    #[serde(default)]
    maximized: bool,
}

#[derive(Debug, Clone, Copy)]
struct MonitorWorkArea {
    x: i32,
    y: i32,
    width: u32,
    height: u32,
    screen_width: u32,
    scale_factor: f64,
}

struct WindowStateTracker {
    path: PathBuf,
    ready: AtomicBool,
    save_seq: AtomicU64,
    latest: Mutex<Option<WindowGeometry>>,
}

fn monitor_work_area(m: &Monitor) -> MonitorWorkArea {
    let wa = m.work_area();
    MonitorWorkArea {
        x: wa.position.x,
        y: wa.position.y,
        width: wa.size.width,
        height: wa.size.height,
        screen_width: m.size().width,
        scale_factor: m.scale_factor(),
    }
}

fn window_state_path() -> PathBuf {
    if let Some(dir) = env::var_os("APPDATA") {
        return PathBuf::from(dir).join(PLUGIN).join(WINDOW_STATE_FILE);
    }
    env::current_exe()
        .ok()
        .and_then(|p| p.parent().map(|d| d.join(WINDOW_STATE_FILE)))
        .unwrap_or_else(|| PathBuf::from(WINDOW_STATE_FILE))
}

fn compute_default_right_geometry(work: MonitorWorkArea) -> WindowGeometry {
    let scale = work.scale_factor.max(0.5);
    let min_w = (MIN_LOGICAL_WIDTH * scale).round() as u32;
    let target_w = (work.screen_width as f64 * DEFAULT_WIDTH_RATIO).round() as u32;
    let width = target_w.max(min_w).min(work.width.max(1));
    let height = work.height.max(1);
    let x = work.x + work.width.saturating_sub(width) as i32;
    let y = work.y;
    WindowGeometry {
        x,
        y,
        width,
        height,
        maximized: false,
    }
}

fn intersection_area(geo: WindowGeometry, work: MonitorWorkArea) -> i64 {
    let gx1 = geo.x as i64;
    let gy1 = geo.y as i64;
    let gx2 = gx1 + geo.width as i64;
    let gy2 = gy1 + geo.height as i64;
    let wx1 = work.x as i64;
    let wy1 = work.y as i64;
    let wx2 = wx1 + work.width as i64;
    let wy2 = wy1 + work.height as i64;
    let ox = (gx2.min(wx2) - gx1.max(wx1)).max(0);
    let oy = (gy2.min(wy2) - gy1.max(wy1)).max(0);
    ox * oy
}

fn clamp_saved_geometry(saved: WindowGeometry, monitors: &[MonitorWorkArea]) -> Option<WindowGeometry> {
    if saved.width < 100 || saved.height < 100 || monitors.is_empty() {
        return None;
    }
    let target = monitors
        .iter()
        .copied()
        .max_by_key(|m| intersection_area(saved, *m))
        .filter(|m| intersection_area(saved, *m) > 0)
        .unwrap_or(monitors[0]);

    let scale = target.scale_factor.max(0.5);
    let min_w = ((MIN_LOGICAL_WIDTH * scale).round() as u32).min(target.width.max(1));
    let min_h = ((MIN_LOGICAL_HEIGHT * scale).round() as u32).min(target.height.max(1));
    let width = saved.width.max(min_w).min(target.width.max(1));
    let height = saved.height.max(min_h).min(target.height.max(1));
    let max_x = target.x + target.width.saturating_sub(width) as i32;
    let max_y = target.y + target.height.saturating_sub(height) as i32;
    let x = saved.x.clamp(target.x, max_x);
    let y = saved.y.clamp(target.y, max_y);
    Some(WindowGeometry {
        x,
        y,
        width,
        height,
        maximized: saved.maximized,
    })
}

fn load_window_geometry(path: &Path) -> Option<WindowGeometry> {
    let raw = fs::read_to_string(path).ok()?;
    let trimmed = raw.trim_start_matches('\u{feff}');
    serde_json::from_str::<WindowGeometry>(trimmed).ok()
}

fn save_window_geometry(path: &Path, geo: WindowGeometry) {
    let Some(parent) = path.parent() else {
        return;
    };
    if !parent.as_os_str().is_empty() {
        let _ = fs::create_dir_all(parent);
    }
    let Ok(json) = serde_json::to_string_pretty(&geo) else {
        return;
    };
    let tmp = path.with_extension("json.tmp");
    if fs::write(&tmp, json).is_ok() {
        if fs::rename(&tmp, path).is_err() {
            let _ = fs::copy(&tmp, path);
            let _ = fs::remove_file(&tmp);
        }
    }
}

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

fn schedule_save(tracker: &Arc<WindowStateTracker>) {
    let seq = tracker.save_seq.fetch_add(1, Ordering::Relaxed) + 1;
    let weak = Arc::clone(tracker);
    thread::spawn(move || {
        thread::sleep(Duration::from_millis(SAVE_DEBOUNCE_MS));
        if weak.save_seq.load(Ordering::Relaxed) == seq {
            let snapshot = *weak.latest.lock().unwrap_or_else(|e| e.into_inner());
            if let Some(geo) = snapshot {
                save_window_geometry(&weak.path, geo);
            }
        }
    });
}

fn main() {
    let tracker = Arc::new(WindowStateTracker {
        path: window_state_path(),
        ready: AtomicBool::new(false),
        save_seq: AtomicU64::new(0),
        latest: Mutex::new(None),
    });
    let setup_tracker = Arc::clone(&tracker);
    let event_tracker = Arc::clone(&tracker);

    tauri::Builder::default()
        .setup(move |app| {
            if let Some(window) = app.get_webview_window("main") {
                let mut monitors: Vec<MonitorWorkArea> = window
                    .available_monitors()
                    .unwrap_or_default()
                    .iter()
                    .map(monitor_work_area)
                    .collect();

                if monitors.is_empty() {
                    if let Ok(Some(m)) = window.current_monitor().or_else(|_| window.primary_monitor()) {
                        monitors.push(monitor_work_area(&m));
                    }
                }

                let preferred = window
                    .primary_monitor()
                    .ok()
                    .flatten()
                    .or_else(|| window.current_monitor().ok().flatten())
                    .map(|m| monitor_work_area(&m));

                let initial = load_window_geometry(&setup_tracker.path)
                    .and_then(|saved| clamp_saved_geometry(saved, &monitors))
                    .or_else(|| preferred.or_else(|| monitors.first().copied()).map(compute_default_right_geometry));

                if let Some(geo) = initial {
                    let _ = window.set_size(PhysicalSize::new(geo.width, geo.height));
                    let _ = window.set_position(PhysicalPosition::new(geo.x, geo.y));
                    if geo.maximized {
                        let _ = window.maximize();
                    }
                    *setup_tracker.latest.lock().unwrap_or_else(|e| e.into_inner()) = Some(geo);
                }

                let _ = window.show();
                setup_tracker.ready.store(true, Ordering::Release);
            }
            Ok(())
        })
        .on_window_event(move |window, event| {
            if window.label() != "main" || !event_tracker.ready.load(Ordering::Acquire) {
                return;
            }
            match event {
                WindowEvent::Moved(_) | WindowEvent::Resized(_) => {
                    if window.is_minimized().unwrap_or(false) {
                        return;
                    }
                    let maximized = window.is_maximized().unwrap_or(false);
                    let mut guard = event_tracker.latest.lock().unwrap_or_else(|e| e.into_inner());
                    if maximized {
                        if let Some(prev) = guard.as_mut() {
                            prev.maximized = true;
                        }
                    } else if let (Ok(pos), Ok(size)) = (window.outer_position(), window.outer_size()) {
                        if size.width >= 100 && size.height >= 100 {
                            *guard = Some(WindowGeometry {
                                x: pos.x,
                                y: pos.y,
                                width: size.width,
                                height: size.height,
                                maximized: false,
                            });
                        }
                    }
                    drop(guard);
                    schedule_save(&event_tracker);
                }
                WindowEvent::CloseRequested { .. } => {
                    let snapshot = *event_tracker.latest.lock().unwrap_or_else(|e| e.into_inner());
                    if let Some(geo) = snapshot {
                        save_window_geometry(&event_tracker.path, geo);
                    }
                }
                _ => {}
            }
        })
        .invoke_handler(tauri::generate_handler![api_ports, set_glass])
        .run(tauri::generate_context!())
        .expect("Unable to start 当你凝视深渊时…");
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

    #[test]
    fn default_geometry_snaps_right_with_ratio_width_and_min_clamp() {
        let fhd = MonitorWorkArea {
            x: 0,
            y: 0,
            width: 1920,
            height: 1040,
            screen_width: 1920,
            scale_factor: 1.0,
        };
        let geo = compute_default_right_geometry(fhd);
        assert_eq!(geo.width, 634);
        assert_eq!(geo.height, 1040);
        assert_eq!(geo.x, 1920 - 634);
        assert_eq!(geo.y, 0);
        assert!(!geo.maximized);

        let laptop = MonitorWorkArea {
            x: 0,
            y: 0,
            width: 1366,
            height: 728,
            screen_width: 1366,
            scale_factor: 1.0,
        };
        let lgeo = compute_default_right_geometry(laptop);
        assert_eq!(lgeo.width, 580);
        assert_eq!(lgeo.x, 1366 - 580);
    }

    #[test]
    fn saved_geometry_clamps_offscreen_and_falls_back_when_monitor_removed() {
        let primary = MonitorWorkArea {
            x: 0,
            y: 0,
            width: 1920,
            height: 1040,
            screen_width: 1920,
            scale_factor: 1.0,
        };
        let secondary = MonitorWorkArea {
            x: 1920,
            y: 0,
            width: 1280,
            height: 1000,
            screen_width: 1280,
            scale_factor: 1.0,
        };
        let on_second = WindowGeometry {
            x: 2000,
            y: 50,
            width: 630,
            height: 800,
            maximized: false,
        };
        assert_eq!(
            clamp_saved_geometry(on_second, &[primary, secondary]),
            Some(on_second)
        );

        let clamped = clamp_saved_geometry(on_second, &[primary]).unwrap();
        assert_eq!(clamped.x, 1920 - 630);
        assert_eq!(clamped.y, 50);

        let tiny = WindowGeometry {
            x: 0,
            y: 0,
            width: 20,
            height: 20,
            maximized: false,
        };
        assert_eq!(clamp_saved_geometry(tiny, &[primary]), None);
    }

    #[test]
    fn window_geometry_round_trips_json_atomically() {
        let dir = env::temp_dir().join(format!("iyglia3-win-{}", std::process::id()));
        let path = dir.join("console-window.json");
        let expected = WindowGeometry {
            x: 1286,
            y: 0,
            width: 634,
            height: 1040,
            maximized: false,
        };
        save_window_geometry(&path, expected);
        assert_eq!(load_window_geometry(&path), Some(expected));
        let _ = fs::remove_dir_all(dir);
    }
}
