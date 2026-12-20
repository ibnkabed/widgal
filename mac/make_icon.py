"""Draws Widgal for Mac's icons from the same shapes as the Windows icon (tools/make_art.py).

    python mac/make_icon.py   ->  mac/App/Assets.xcassets (AppIcon: the shapes on a dark macOS tile, every size;
                                  MenuIcon: the one-colour mark for the menu bar, as a template image)
"""
import json
import sys
from pathlib import Path

from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "tools"))
import make_art  # noqa: E402

ASSETS = HERE / "App" / "Assets.xcassets"
TILE = (32, 32, 32, 255)


def mac_icon(size):
    """The macOS shape: a rounded tile inset by about a tenth (Apple's grid), the Widgal shapes inside it."""
    s = size * 4
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    inset = s * 100 / 1024
    ImageDraw.Draw(im).rounded_rectangle([inset, inset, s - inset, s - inset], radius=s * 185 / 1024, fill=TILE)
    mark = make_art.shapes(int(s * .62), (make_art.TEAL, make_art.YELLOW, make_art.RED), make_art.INK)
    im.alpha_composite(mark, ((s - mark.width) // 2, (s - mark.height) // 2 + int(s * .01)))
    return im.resize((size, size), Image.LANCZOS)


def write_set(folder, images, info):
    folder.mkdir(parents=True, exist_ok=True)
    for name, im in images.items():
        im.save(folder / name)
    (folder / "Contents.json").write_text(json.dumps(info, indent=2), encoding="utf-8")


def main():
    ASSETS.mkdir(parents=True, exist_ok=True)
    (ASSETS / "Contents.json").write_text(json.dumps({"info": {"author": "xcode", "version": 1}}, indent=2), encoding="utf-8")
    images, entries = {}, []
    for points in (16, 32, 128, 256, 512):
        for scale in (1, 2):
            name = f"icon_{points}x{points}{'@2x' if scale == 2 else ''}.png"
            images[name] = mac_icon(points * scale)
            entries.append({"idiom": "mac", "size": f"{points}x{points}", "scale": f"{scale}x", "filename": name})
    write_set(ASSETS / "AppIcon.appiconset", images, {"images": entries, "info": {"author": "xcode", "version": 1}})
    menu = {"menu.png": make_art.tray_icon(18, (0, 0, 0, 255)), "menu@2x.png": make_art.tray_icon(36, (0, 0, 0, 255))}
    write_set(ASSETS / "MenuIcon.imageset", menu, {
        "images": [{"idiom": "universal", "scale": "1x", "filename": "menu.png"},
                   {"idiom": "universal", "scale": "2x", "filename": "menu@2x.png"}],
        "info": {"author": "xcode", "version": 1}, "properties": {"template-rendering-intent": "template"}})


if __name__ == "__main__":
    main()
