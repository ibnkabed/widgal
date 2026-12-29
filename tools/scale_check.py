"""Opens the real window on a Windows machine of the cloud build at several screen sizes and display scales, and checks
that it grows with the scale and stays whole inside the screen.

    python tools/scale_check.py "<window title>" <width>x<height> <out folder> -- <the command that starts the app>

The size is the window's own at 100%; 0 as the height leaves the height to the app. It changes the screen, so it runs only
where CI is set. A picture of the window is saved for every scale.
"""
from __future__ import annotations

import ctypes
import os
import subprocess
import sys
import time
from ctypes import wintypes
from pathlib import Path

user32 = ctypes.WinDLL("user32")
user32.SetProcessDpiAwarenessContext.argtypes = [ctypes.c_ssize_t]
user32.SetProcessDpiAwarenessContext(-4)                 # real pixels, on every scale
sys.path.insert(0, str(Path(__file__).parent))
from flyout_check import until, windows  # noqa: E402

# The scale here changes without a new sign-in, and a program would keep the old one. This Windows compatibility setting
# («use the DPI that's set for my main display when I open this program») gives it the scale of a user who signed in with it.
os.environ["__COMPAT_LAYER"] = "PerProcessSystemDpiForceOn"
STEPS = [100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500]
SCREENS = [(1920, 1080, 100), (1920, 1080, 125), (1920, 1080, 150), (1920, 1080, 175), (1366, 768, 125), (1366, 768, 150)]


class Header(ctypes.Structure):
    _fields_ = [("type", ctypes.c_int), ("size", wintypes.UINT), ("low", wintypes.DWORD), ("high", wintypes.LONG),
                ("id", wintypes.UINT)]


class ScaleGet(ctypes.Structure):
    _fields_ = [("h", Header), ("least", ctypes.c_int), ("now", ctypes.c_int), ("most", ctypes.c_int)]


class ScaleSet(ctypes.Structure):
    _fields_ = [("h", Header), ("step", ctypes.c_int)]


def source() -> tuple[int, int, int]:
    """The adapter and the number of the first active screen."""
    paths, modes = wintypes.UINT(), wintypes.UINT()
    user32.GetDisplayConfigBufferSizes(2, ctypes.byref(paths), ctypes.byref(modes))
    path, mode = (ctypes.c_ubyte * (72 * paths.value))(), (ctypes.c_ubyte * (64 * modes.value))()
    if user32.QueryDisplayConfig(2, ctypes.byref(paths), path, ctypes.byref(modes), mode, None):
        raise OSError("QueryDisplayConfig")
    low, high, number = ctypes.cast(path, ctypes.POINTER(ctypes.c_uint32 * 3)).contents
    return low, ctypes.c_int32(high).value, number


def scale_to(percent: int) -> bool:
    low, high, number = source()
    get = ScaleGet(Header(-3, ctypes.sizeof(ScaleGet), low, high, number))
    if user32.DisplayConfigGetDeviceInfo(ctypes.byref(get)):
        return False
    first = -get.least                                    # the recommended scale is step 0
    step = STEPS.index(percent) - first
    if step > get.most:
        return False
    change = ScaleSet(Header(-4, ctypes.sizeof(ScaleSet), low, high, number), step)
    return user32.DisplayConfigSetDeviceInfo(ctypes.byref(change)) == 0


def screen_to(width: int, height: int) -> None:
    mode = (ctypes.c_ubyte * 220)()                       # DEVMODEW
    ctypes.c_ushort.from_buffer(mode, 68).value = 220
    ctypes.c_uint32.from_buffer(mode, 72).value = 0x180000     # DM_PELSWIDTH | DM_PELSHEIGHT
    ctypes.c_uint32.from_buffer(mode, 172).value = width
    ctypes.c_uint32.from_buffer(mode, 176).value = height
    print(f"screen {width}x{height}:", user32.ChangeDisplaySettingsW(mode, 0), flush=True)


def owner(hwnd: int) -> int:
    pid = wintypes.DWORD()
    user32.GetWindowThreadProcessId(ctypes.c_ssize_t(hwnd), ctypes.byref(pid))
    return pid.value


def main() -> int:
    if not os.environ.get("CI"):
        raise SystemExit("This check changes the screen: it runs only on the cloud build.")
    title, size, out, command = sys.argv[1], sys.argv[2], Path(sys.argv[3]), sys.argv[sys.argv.index("--") + 1:]
    width, height = map(int, size.split("x"))
    out.mkdir(parents=True, exist_ok=True)
    from PIL import ImageGrab
    bad = tried = 0
    for w, h, percent in SCREENS:
        name = f"{w}x{h}-{percent}"
        screen_to(w, h)
        time.sleep(1)
        if not scale_to(percent):
            print("skip", name, "is not offered by this machine", flush=True)
            continue
        time.sleep(2)
        app = subprocess.Popen(command)
        if until(lambda: windows(title), 90) is None:
            print("FAIL", name, "never opened", flush=True)
            bad += 1
        else:
            time.sleep(5)
            r, area = wintypes.RECT(), wintypes.RECT()
            if not windows(title):                        # another program came in front and hid it: opened again, as a user would
                print("     opened again", flush=True)
                subprocess.Popen(command)
                until(lambda: windows(title), 30)
                time.sleep(1)
            hwnd = (windows(title) or [0])[0]
            user32.GetWindowRect(ctypes.c_ssize_t(hwnd), ctypes.byref(r))
            user32.SystemParametersInfoW(0x30, 0, ctypes.byref(area), 0)
            got, tall = r.right - r.left, r.bottom - r.top
            room_w, room_h = area.right - area.left, area.bottom - area.top
            inside = r.left >= area.left - 1 and r.top >= area.top - 1 and r.right <= area.right + 1 and r.bottom <= area.bottom + 1
            zoom = min(1.0, room_h / (height * percent / 100)) if height else 1.0
            whole = got >= width * percent / 100 * zoom * .93 and (not height or tall >= height * percent / 100 * zoom * .93)
            good = bool(hwnd) and inside and whole
            tried += 1
            bad += not good
            print("ok  " if good else "FAIL", name, f"window {got}x{tall} at {r.left},{r.top}; room {room_w}x{room_h}; "
                  f"at 100% {got / percent * 100:.0f}x{tall / percent * 100:.0f}; inside {inside}; whole {whole}; "
                  f"its DPI {user32.GetDpiForWindow(ctypes.c_ssize_t(hwnd))}", flush=True)
            ImageGrab.grab().save(out / f"scale-{name}.png")
        for pid in {app.pid, *map(owner, windows(title))}:
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(pid)], capture_output=True)
        until(lambda: not windows(title), 10)
        time.sleep(2)
    print(f"{tried} scales tried, {bad} failed")
    return 1 if bad or not tried else 0


if __name__ == "__main__":
    sys.exit(main())
