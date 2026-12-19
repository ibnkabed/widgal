"""Draws Widgal's icons and writes the package files for the lock screen provider.

Each size is drawn on its own from the shapes, not upscaled (windows-dev.md).
"""
import io
import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parents[1]
PKG = HERE / "provider" / "pkg"
ASSETS = PKG / "Assets"
SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
TEAL, YELLOW, RED, INK = (45, 212, 191, 255), (255, 214, 10, 255), (255, 59, 78, 255), (20, 24, 28, 255)
TILE = (32, 32, 32, 255)
# The tray icon's states: blue while reading, orange or red when something could not be read.
STATES = {"green": (92, 214, 130, 255), "blue": (10, 132, 255, 255), "orange": (245, 166, 35, 255), "red": (240, 80, 70, 255)}
CLSID = "A82C8950-F2D9-443E-A11A-D205840CE862"

def shapes(size, colours, line):
    """A tall card, a small card, and a tilted square leaving them."""
    s = size * 4
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    lw = int(s * .035) if line else 0
    d.rounded_rectangle([s * .07, s * .12, s * .50, s * .90], radius=s * .1, fill=colours[0], outline=line, width=lw)
    d.rounded_rectangle([s * .55, s * .56, s * .93, s * .90], radius=s * .08, fill=colours[1], outline=line, width=lw)
    half = int(s * .165)
    box = half * 4
    c = box // 2
    t = Image.new("RGBA", (box, box), (0, 0, 0, 0))
    ImageDraw.Draw(t).rounded_rectangle([c - half, c - half, c + half, c + half], radius=half * .3,
                                        fill=colours[2], outline=line, width=lw)
    t = t.rotate(45, resample=Image.BICUBIC)
    x, y = int(s * .745 - c), int(s * .285 - c)
    im.alpha_composite(t, (max(x, 0), max(y, 0)), (max(-x, 0), max(-y, 0)))
    return im.resize((size, size), Image.LANCZOS)


def app_icon(size):
    return shapes(size, (TEAL, YELLOW, RED), INK if size >= 32 else None)


def tray_icon(size, colour=(255, 255, 255, 255)):
    """One colour, so it sits with the white icons beside it and can show the state."""
    return shapes(size, (colour, colour, colour), None)


def dib(im):
    """A 32-bit frame as ICO stores it: bottom-up BGRA with an empty AND mask."""
    w, h = im.size
    px = im.tobytes("raw", "BGRA", 0, -1)
    mask = b"\0" * (((w + 31) // 32) * 4 * h)
    head = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(px) + len(mask), 0, 0, 0, 0)
    return head + px + mask


def write_ico(path, draw):
    blobs = []
    for size in SIZES:
        im = draw(size)
        if size == 256:
            buf = io.BytesIO()
            im.save(buf, "PNG")
            blobs.append((size, buf.getvalue()))
        else:
            blobs.append((size, dib(im)))
    out = struct.pack("<HHH", 0, 1, len(blobs))
    offset = 6 + 16 * len(blobs)
    for size, data in blobs:
        side = 0 if size == 256 else size
        out += struct.pack("<BBBBHHII", side, side, 0, 0, 1, 32, len(data), offset)  # planes = 1, bpp = 32
        offset += len(data)
    Path(path).write_bytes(out + b"".join(d for _, d in blobs))


def check_ico(path):
    data = Path(path).read_bytes()
    count = struct.unpack("<H", data[4:6])[0]
    seen = []
    for i in range(count):
        w, _, _, _, planes, bpp, _, _ = struct.unpack("<BBBBHHII", data[6 + 16 * i:22 + 16 * i])
        assert planes == 1 and bpp == 32, path
        seen.append(w or 256)
    assert sorted(seen) == SIZES, seen


def definition(did, name):
    return f'''                  <Definition Id="{did}" DisplayName="{name}" Description="{name}">
                    <Capabilities>
                      <Capability><Size Name="small" /></Capability>
                      <Capability><Size Name="medium" /></Capability>
                      <Capability><Size Name="large" /></Capability>
                    </Capabilities>
                    <ThemeResources>
                      <Icons><Icon Path="Assets\\app-{did}.png" /></Icons>
                      <Screenshots><Screenshot Path="Assets\\Screenshot.png" DisplayAltText="{name}" /></Screenshots>
                      <DarkMode />
                      <LightMode />
                    </ThemeResources>
                  </Definition>'''


def manifest(version):
    slots = [("custom%d" % i, "Widgal %d" % i) for i in (1, 2, 3)]
    defs = "\n".join(definition(k, n) for k, n in slots)
    return f'''<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
         xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
         xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3"
         xmlns:com="http://schemas.microsoft.com/appx/manifest/com/windows10"
         xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
         IgnorableNamespaces="uap uap3 com rescap">
  <Identity Name="IbnKabed.WidgalWidgets" Publisher="CN=Widgal Widgets" Version="{version}" ProcessorArchitecture="x64" />
  <Properties>
    <DisplayName>Widgal</DisplayName>
    <PublisherDisplayName>IbnKabed</PublisherDisplayName>
    <Logo>Assets\\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.22000.0" MaxVersionTested="10.0.26100.0" />
    <PackageDependency Name="Microsoft.WindowsAppRuntime.1.8" MinVersion="8000.806.2252.0" Publisher="CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US" />
  </Dependencies>
  <Resources><Resource Language="en-us" /></Resources>
  <Capabilities><rescap:Capability Name="runFullTrust" /></Capabilities>
  <Applications>
    <Application Id="App" Executable="WidgalProvider.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="Widgal" Description="Widgal" BackgroundColor="transparent"
                          Square150x150Logo="Assets\\Square150x150Logo.png" Square44x44Logo="Assets\\Square44x44Logo.png" AppListEntry="none" />
      <Extensions>
        <com:Extension Category="windows.comServer">
          <com:ComServer>
            <com:ExeServer Executable="WidgalProvider.exe" Arguments="-RegisterProcessAsComServer" DisplayName="Widgal">
              <com:Class Id="{CLSID}" DisplayName="Widgal" />
            </com:ExeServer>
          </com:ComServer>
        </com:Extension>
        <uap3:Extension Category="windows.appExtension">
          <uap3:AppExtension Name="com.microsoft.windows.widgets" DisplayName="Widgal" Id="IbnKabedWidgalWidgets" PublicFolder="Public">
            <uap3:Properties>
              <WidgetProvider>
                <ProviderIcons><Icon Path="Assets\\StoreLogo.png" /></ProviderIcons>
                <Activation><CreateInstance ClassId="{CLSID}" /></Activation>
                <Definitions>
{defs}
                </Definitions>
              </WidgetProvider>
            </uap3:Properties>
          </uap3:AppExtension>
        </uap3:Extension>
      </Extensions>
    </Application>
  </Applications>
</Package>
'''


def main():
    version = sys.argv[1] if len(sys.argv) > 1 else "1.0.0.0"
    (HERE / "assets").mkdir(exist_ok=True)
    write_ico(HERE / "assets" / "Widgal.ico", app_icon)
    write_ico(HERE / "assets" / "Widgal-tray.ico", tray_icon)
    check_ico(HERE / "assets" / "Widgal.ico")
    check_ico(HERE / "assets" / "Widgal-tray.ico")
    for name, colour in STATES.items():
        path = HERE / "assets" / ("Widgal-tray-%s.ico" % name)
        write_ico(path, lambda size, c=colour: tray_icon(size, c))
        check_ico(path)
    ASSETS.mkdir(parents=True, exist_ok=True)
    (PKG / "Public").mkdir(exist_ok=True)
    (PKG / "Public" / "readme.txt").write_text("Widgal", encoding="utf-8")
    for name, size in (("StoreLogo", 50), ("Square150x150Logo", 150), ("Square44x44Logo", 44)):
        app_icon(size).save(ASSETS / (name + ".png"))
    shot = Image.new("RGBA", (300, 304), TILE)
    logo = app_icon(160)
    shot.paste(logo, (70, 72), logo)
    shot.save(ASSETS / "Screenshot.png")
    for i in (1, 2, 3):
        app_icon(256).save(ASSETS / ("app-custom%d.png" % i))
    (PKG / "AppxManifest.xml").write_text(manifest(version), encoding="utf-8")
    print("art and manifest ready", version)


if __name__ == "__main__":
    main()
