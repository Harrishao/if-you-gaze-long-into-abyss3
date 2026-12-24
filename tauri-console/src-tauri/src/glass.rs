// DWM blur is a fixed kernel. Blend two click-through surfaces behind the
// WebView so that the map can add blur even when the rest of the UI is clear.
use raw_window_handle::{RawWindowHandle, Win32WindowHandle, WindowHandle};
use std::{cell::RefCell, num::NonZeroIsize, ptr::null_mut, sync::Once};
use windows_sys::Win32::{
    Foundation::*,
    Graphics::Gdi::{ClientToScreen, GetStockObject, BLACK_BRUSH, HBRUSH},
    UI::{Shell::*, WindowsAndMessaging::*},
};

const LAYER_CLASS: *const u16 = windows_sys::w!("IYGLIA3GlassLayer");
static REGISTER_LAYER_CLASS: Once = Once::new();

unsafe fn ensure_layer_class() {
    REGISTER_LAYER_CLASS.call_once(|| {
        let wc = WNDCLASSW {
            style: CS_HREDRAW | CS_VREDRAW,
            lpfnWndProc: Some(DefWindowProcW),
            cbClsExtra: 0,
            cbWndExtra: 0,
            hInstance: null_mut(),
            hIcon: null_mut(),
            hCursor: null_mut(),
            hbrBackground: GetStockObject(BLACK_BRUSH) as HBRUSH,
            lpszMenuName: null_mut(),
            lpszClassName: LAYER_CLASS,
        };
        RegisterClassW(&wc);
    });
}

#[derive(Default)]
struct Layer {
    hwnd: HWND,
    strength: u8,
}

impl Layer {
    // Called only on the parent window's UI thread. Use a custom BLACK_BRUSH
    // window class (RGB 0,0,0 is transparent in DWM blur composition) so the
    // surface doesn't inherit STATIC's COLOR_BTNFACE light-gray wash.
    // The layers have no owner (an owned window would be forced above the WebView).
    unsafe fn place(&mut self, after: HWND, rect: RECT, strength: u8) {
        if strength == 0 || rect.right <= rect.left || rect.bottom <= rect.top {
            if !self.hwnd.is_null() {
                ShowWindow(self.hwnd, SW_HIDE);
            }
            return;
        }
        if self.hwnd.is_null() {
            ensure_layer_class();
            let hwnd = CreateWindowExW(
                WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT,
                LAYER_CLASS,
                null_mut(),
                WS_POPUP,
                0,
                0,
                0,
                0,
                null_mut(),
                null_mut(),
                null_mut(),
                null_mut(),
            );
            let Some(id) = NonZeroIsize::new(hwnd as isize) else {
                return;
            };
            let handle =
                WindowHandle::borrow_raw(RawWindowHandle::Win32(Win32WindowHandle::new(id)));
            if window_vibrancy::apply_blur(handle, None).is_err() {
                DestroyWindow(hwnd);
                return;
            }
            self.hwnd = hwnd;
        }
        if self.strength != strength {
            self.strength = strength;
            SetLayeredWindowAttributes(
                self.hwnd,
                0,
                (strength.min(100) as u16 * 255 / 100) as u8,
                LWA_ALPHA,
            );
        }
        SetWindowPos(
            self.hwnd,
            after,
            rect.left,
            rect.top,
            rect.right - rect.left,
            rect.bottom - rect.top,
            SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER,
        );
    }
}

#[derive(Default)]
struct Glass {
    base: Layer,
    map: Layer,
    blur: u8,
    map_blur: u8,
    bounds: [i32; 4],
}

impl Glass {
    unsafe fn sync(&mut self, hwnd: HWND) {
        let mut origin = POINT::default();
        let mut client = RECT::default();
        if IsWindowVisible(hwnd) != 0 && IsIconic(hwnd) == 0 {
            ClientToScreen(hwnd, &mut origin);
            GetClientRect(hwnd, &mut client);
        }
        let [x, y, r, b] = self.bounds;
        let screen = |x: i32, y: i32| POINT {
            x: origin.x + x.clamp(0, client.right),
            y: origin.y + y.clamp(0, client.bottom),
        };
        let rect = |a: POINT, b: POINT| RECT {
            left: a.x,
            top: a.y,
            right: b.x,
            bottom: b.y,
        };
        let map = rect(screen(x, y), screen(r, b));
        self.map.place(hwnd, map, self.map_blur);
        let after = if self.map.hwnd.is_null() || IsWindowVisible(self.map.hwnd) == 0 {
            hwnd
        } else {
            self.map.hwnd
        };
        self.base.place(
            after,
            rect(origin, screen(client.right, client.bottom)),
            self.blur,
        );
    }
}

// One main window. Ignore reentrant position notifications from SetWindowPos.
thread_local! {
    static GLASS: RefCell<Option<Glass>> = const { RefCell::new(None) };
}

unsafe extern "system" fn track(
    hwnd: HWND,
    msg: u32,
    w: WPARAM,
    l: LPARAM,
    id: usize,
    _: usize,
) -> LRESULT {
    if msg == WM_NCDESTROY {
        RemoveWindowSubclass(hwnd, Some(track), id);
        GLASS.with(|cell| {
            if let Some(g) = cell.take() {
                for h in [g.map.hwnd, g.base.hwnd] {
                    if !h.is_null() {
                        DestroyWindow(h);
                    }
                }
            }
        });
    } else if msg == WM_WINDOWPOSCHANGED {
        GLASS.with(|cell| {
            if let Ok(mut state) = cell.try_borrow_mut() {
                if let Some(g) = state.as_mut() {
                    g.sync(hwnd);
                }
            }
        });
    }
    DefSubclassProc(hwnd, msg, w, l)
}

pub fn update(handle: usize, blur: u8, map_blur: u8, bounds: [i32; 4]) {
    let hwnd = handle as HWND;
    GLASS.with(|cell| unsafe {
        let mut state = cell.borrow_mut();
        if state.is_none() && SetWindowSubclass(hwnd, Some(track), 1, 0) == 0 {
            return;
        }
        let g = state.get_or_insert_with(Glass::default);
        g.blur = blur;
        g.map_blur = map_blur;
        g.bounds = bounds;
        g.sync(hwnd);
    });
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn glass_layer_class_uses_black_brush() {
        unsafe {
            ensure_layer_class();
            let hwnd = CreateWindowExW(
                WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_TRANSPARENT,
                LAYER_CLASS,
                null_mut(),
                WS_POPUP,
                0,
                0,
                0,
                0,
                null_mut(),
                null_mut(),
                null_mut(),
                null_mut(),
            );
            assert!(!hwnd.is_null());
            let brush = GetClassLongPtrW(hwnd, GCLP_HBRBACKGROUND) as HBRUSH;
            DestroyWindow(hwnd);
            assert_eq!(brush, GetStockObject(BLACK_BRUSH) as HBRUSH);
        }
    }
}
