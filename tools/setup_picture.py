"""One-time look at the Setup page: opens it with its own button at several scales and saves a picture (cloud only)."""
import ctypes
import os
import subprocess
import sys
import time

sys.path.insert(0, "tools")
import scale_check as s  # noqa: E402
from PIL import ImageGrab  # noqa: E402

assert os.environ.get("CI")
u, out = s.user32, sys.argv[1]


def button(parent: int, text: str) -> int:
    found = []

    @ctypes.WINFUNCTYPE(ctypes.c_int, ctypes.c_ssize_t, ctypes.c_ssize_t)
    def each(h, _):
        t = ctypes.create_unicode_buffer(99)
        u.GetWindowTextW(ctypes.c_ssize_t(h), t, 99)
        if t.value == text:
            found.append(h)
        return 1
    u.EnumChildWindows(ctypes.c_ssize_t(parent), each, 0)
    return found[0]


for w, h, p in ((1920, 1080, 100), (1920, 1080, 175), (1366, 768, 125)):
    s.screen_to(w, h)
    time.sleep(1)
    s.scale_to(p)
    time.sleep(2)
    app = subprocess.Popen(sys.argv[2:])
    s.until(lambda: s.windows("Widgal"), 60)
    time.sleep(4)
    hwnd = s.windows("Widgal")[0]
    u.PostMessageW(ctypes.c_ssize_t(button(hwnd, "Setup")), 0xF5, 0, 0)      # BM_CLICK
    time.sleep(2)
    ImageGrab.grab().save(f"{out}/setup-{w}-{p}.png")
    r = s.wintypes.RECT()
    u.GetWindowRect(ctypes.c_ssize_t(hwnd), ctypes.byref(r))
    u.SetCursorPos((r.left + r.right) // 2, r.top + (r.bottom - r.top) * 38 // 100)      # over a label: the page scrolls
    for _ in range(12):
        u.mouse_event(0x800, 0, 0, ctypes.c_ulong(-120 & 0xFFFFFFFF), 0)
        time.sleep(.05)
    time.sleep(1)
    ImageGrab.grab().save(f"{out}/setup-{w}-{p}-end.png")
    app.kill()
    time.sleep(2)
