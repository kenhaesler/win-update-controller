use serde::{Deserialize, Serialize};
use std::sync::Mutex;
use tauri::{Manager, WebviewWindow};

/// `x`/`y` are the physical outer origin; `width`/`height` are the logical inner size.
/// `scale` is the factor the size was divided by. Files from 0.1.4 and earlier lack it.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
pub struct Geometry { x: i32, y: i32, width: f64, height: f64, maximized: bool, #[serde(default)] scale: Option<f64> }
#[derive(Default)]
pub struct WindowState(pub Mutex<Option<Geometry>>);

/// Physical monitor bounds and scale factor.
#[derive(Clone, Copy, Debug, PartialEq)]
struct Screen { x: i32, y: i32, width: u32, height: u32, scale: f64 }

impl From<&tauri::Monitor> for Screen {
    fn from(m: &tauri::Monitor) -> Self {
        let p = m.position(); let s = m.size();
        Screen { x: p.x, y: p.y, width: s.width, height: s.height, scale: m.scale_factor() }
    }
}

/// Logical area of the saved window that lies on `screen`. Without a saved scale, the window is
/// measured as it would be on `screen`; comparing logical areas stops high-DPI screens winning
/// only because the window covers more physical pixels there.
fn overlap(saved: &Geometry, screen: &Screen) -> f64 {
    let scale = saved.scale.filter(|s| s.is_finite() && *s > 0.0).unwrap_or(screen.scale);
    let span = |start: i32, length: f64, screen_start: i32, screen_length: u32| {
        let (start, screen_start) = (f64::from(start), f64::from(screen_start));
        ((start + length * scale).min(screen_start + f64::from(screen_length)) - start.max(screen_start)).max(0.0) / scale
    };
    span(saved.x, saved.width, screen.x, screen.width) * span(saved.y, saved.height, screen.y, screen.height)
}

/// The screen showing most of the saved window, or the first one if it is off every screen.
/// The origin alone is not enough: invisible borders put a snapped window's origin on the neighbour.
fn choose_screen(saved: &Geometry, screens: &[Screen]) -> Option<Screen> {
    let mut best = *screens.first()?;
    for screen in &screens[1..] {
        if overlap(saved, screen) > overlap(saved, &best) { best = *screen; }
    }
    Some(best)
}

/// Shrinks and moves the saved window to fit on `screen`.
fn clamp_to_screen(mut saved: Geometry, screen: &Screen) -> Geometry {
    let (width, height, scale) = (f64::from(screen.width), f64::from(screen.height), screen.scale);
    saved.width = saved.width.min((width / scale - 40.0).max(680.0));
    saved.height = saved.height.min((height / scale - 80.0).max(560.0));
    saved.x = saved.x.clamp(screen.x, screen.x.saturating_add((width - saved.width * scale).max(0.0) as i32));
    saved.y = saved.y.clamp(screen.y, screen.y.saturating_add((height - saved.height * scale - 40.0).max(0.0) as i32));
    saved.scale = Some(scale);
    saved
}

fn path(window: &WebviewWindow) -> Option<std::path::PathBuf> {
    window.app_handle().path().app_data_dir().ok().map(|p| p.join("window-state.json"))
}
pub fn restore(window: &WebviewWindow) {
    let Some(file) = path(window) else { return };
    let Ok(bytes) = std::fs::read(file) else { return };
    let Ok(saved) = serde_json::from_slice::<Geometry>(&bytes) else { return };
    if !saved.width.is_finite() || !saved.height.is_finite() || saved.width < 680.0 || saved.height < 560.0 { return }
    let Ok(monitors) = window.available_monitors() else { return };
    let screens: Vec<Screen> = monitors.iter().map(Screen::from).collect();
    let Some(screen) = choose_screen(&saved, &screens) else { return };
    let saved = clamp_to_screen(saved, &screen);
    let _ = window.set_size(tauri::LogicalSize::new(saved.width, saved.height));
    let _ = window.set_position(tauri::PhysicalPosition::new(saved.x, saved.y));
    let maximized = saved.maximized;
    *window.app_handle().state::<WindowState>().0.lock().unwrap() = Some(saved);
    if maximized { let _ = window.maximize(); }
}
pub fn capture(window: &WebviewWindow) {
    if window.is_minimized().unwrap_or(true) { return }
    let maximized = window.is_maximized().unwrap_or(false);
    let binding = window.app_handle().state::<WindowState>();
    let Ok(mut state) = binding.0.lock() else { return };
    if maximized {
        if let Some(saved) = state.as_mut() { saved.maximized = true; }
        return;
    }
    if let (Ok(p), Ok(s), Ok(scale)) = (window.outer_position(), window.inner_size(), window.scale_factor()) {
        *state = Some(Geometry { x: p.x, y: p.y, width: s.width as f64 / scale, height: s.height as f64 / scale, maximized: false, scale: Some(scale) });
    }
}
pub fn save(window: &WebviewWindow) {
    capture(window);
    let Some(file) = path(window) else { return };
    let state = window.app_handle().state::<WindowState>();
    let Ok(saved) = state.0.lock() else { return };
    if let Some(saved) = saved.as_ref() {
        if let (Some(parent), Ok(bytes)) = (file.parent(), serde_json::to_vec(saved)) {
            if std::fs::create_dir_all(parent).is_ok() { let _ = std::fs::write(file, bytes); }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const LEFT: Screen = Screen { x: 0, y: 0, width: 1920, height: 1080, scale: 1.0 };
    const RIGHT: Screen = Screen { x: 1920, y: 0, width: 1920, height: 1080, scale: 1.0 };
    const RIGHT_4K: Screen = Screen { x: 1920, y: 0, width: 3840, height: 2160, scale: 2.0 };

    fn window(x: i32, y: i32, width: f64, height: f64, scale: Option<f64>) -> Geometry {
        Geometry { x, y, width, height, maximized: false, scale }
    }

    #[test]
    fn window_snapped_to_second_monitor_stays_there() {
        for scale in [Some(1.0), None] {
            let saved = window(1913, 0, 960.0, 1000.0, scale);
            assert_eq!(choose_screen(&saved, &[LEFT, RIGHT]), Some(RIGHT));
            let placed = clamp_to_screen(saved, &RIGHT);
            assert_eq!((placed.x, placed.y, placed.width, placed.height), (1920, 0, 960.0, 1000.0));
        }
    }

    #[test]
    fn monitors_at_negative_coordinates_are_matched() {
        let left = Screen { x: -1920, y: -200, ..LEFT };
        let above = Screen { x: 0, y: -1080, ..LEFT };
        let screens = [LEFT, left, above];
        // Snapped to the left edge of the primary: the origin is on `left`.
        assert_eq!(choose_screen(&window(-7, 0, 960.0, 1000.0, Some(1.0)), &screens), Some(LEFT));
        assert_eq!(choose_screen(&window(-1500, -100, 1280.0, 850.0, Some(1.0)), &screens), Some(left));
        assert_eq!(choose_screen(&window(200, -900, 1280.0, 850.0, Some(1.0)), &screens), Some(above));
        let placed = clamp_to_screen(window(-1927, -210, 960.0, 850.0, Some(1.0)), &left);
        assert_eq!((placed.x, placed.y), (-1920, -200));
    }

    #[test]
    fn mixed_dpi_snapped_window_stays_on_scaled_monitor() {
        for scale in [Some(2.0), None] {
            let saved = window(1906, 0, 960.0, 1000.0, scale);
            assert_eq!(choose_screen(&saved, &[LEFT, RIGHT_4K]), Some(RIGHT_4K));
        }
    }

    #[test]
    fn mixed_dpi_does_not_favour_the_scaled_monitor() {
        // Right half of the 100% monitor; at 200% it would reach far into the neighbour.
        for scale in [Some(1.0), None] {
            let saved = window(953, 0, 960.0, 1000.0, scale);
            assert_eq!(choose_screen(&saved, &[RIGHT_4K, LEFT]), Some(LEFT));
        }
        // 60% on the left monitor: only the saved scale gives the true rectangle.
        assert_eq!(choose_screen(&window(1320, 0, 1000.0, 800.0, Some(1.0)), &[LEFT, RIGHT_4K]), Some(LEFT));
    }

    #[test]
    fn off_screen_window_falls_back_to_first_monitor() {
        let saved = window(9000, 9000, 1280.0, 850.0, Some(1.0));
        assert_eq!(choose_screen(&saved, &[RIGHT, LEFT]), Some(RIGHT));
        let placed = clamp_to_screen(saved, &LEFT);
        assert_eq!((placed.x, placed.y), (640, 190));
        assert_eq!(choose_screen(&placed, &[]), None);
    }

    #[test]
    fn clamping_uses_the_target_monitor_scale() {
        let placed = clamp_to_screen(window(5000, 2000, 1280.0, 850.0, Some(1.0)), &RIGHT_4K);
        assert_eq!((placed.x, placed.y), (1920 + 3840 - 2560, 2160 - 1700 - 40));
        assert_eq!((placed.width, placed.height, placed.scale), (1280.0, 850.0, Some(2.0)));
        let placed = clamp_to_screen(window(0, 0, 3000.0, 2000.0, Some(1.0)), &RIGHT_4K);
        assert_eq!((placed.x, placed.y, placed.width, placed.height), (1920, 0, 1880.0, 1000.0));
        let tiny = Screen { width: 640, height: 480, ..LEFT };
        let placed = clamp_to_screen(window(50, 50, 1280.0, 850.0, None), &tiny);
        assert_eq!((placed.x, placed.y, placed.width, placed.height), (0, 0, 680.0, 560.0));
    }

    #[test]
    fn state_saved_without_scale_still_loads() {
        let saved: Geometry = serde_json::from_str(r#"{"x":1,"y":2,"width":1280.0,"height":850.0,"maximized":true}"#).unwrap();
        assert_eq!(saved, Geometry { maximized: true, ..window(1, 2, 1280.0, 850.0, None) });
        // A corrupt scale is ignored rather than breaking the comparison.
        assert_eq!(choose_screen(&window(2000, 0, 960.0, 800.0, Some(0.0)), &[LEFT, RIGHT]), Some(RIGHT));
    }
}
