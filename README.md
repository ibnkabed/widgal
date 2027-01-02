<p align="center"><img src=".github/readme/icon.png" width="120" alt="Widgal"></p>

<h1 align="center">Widgal</h1>

<p align="center"><b>Your PC or Mac at a glance: widgets on the desktop, the taskbar or menu bar, the lock screen and your iPhone.</b></p>

<p align="center"><a href="https://youtu.be/C_rkwVyTie8"><img src=".github/readme/demo.gif" width="760" alt="Widgal in one minute (watch on YouTube)"></a></p>

<p align="center"><a href="https://widgal.pages.dev">Website</a> · <a href="https://youtu.be/C_rkwVyTie8">Watch the video on YouTube</a></p>

<p align="center">
  <a href="https://github.com/ibnkabed/widgal-desktop/releases/latest/download/Widgal.exe"><img src="https://img.shields.io/badge/Download-Widgal.exe-1E5BD8?style=for-the-badge&logo=windows&logoColor=white" alt="Download Widgal.exe"></a>
  <a href="https://github.com/ibnkabed/widgal-desktop/releases/latest/download/Widgal-Mac.dmg"><img src="https://img.shields.io/badge/Download-Mac-111111?style=for-the-badge&logo=apple&logoColor=white" alt="Download Widgal for Mac"></a>
</p>

<p align="center"><img src=".github/readme/card-device.png" width="330" alt="Device widget"> <img src=".github/readme/card-weather.png" width="260" alt="Weather widget"></p>

Widgal is one small `Widgal.exe`: no installer, no account, nothing to set up. It starts with templates ready to use, and you pick what each one shows and where.

## What it shows

- **Device:** CPU, RAM, GPU memory in use, heat, free space on C:, battery, the app using the most RAM, uptime, Bluetooth devices and their batteries.
- **Net:** today's top download speed on the taskbar, read from your network adapter with no traffic of its own. Click it for the last 10 minutes, or press **Test** for a Speedtest by Ookla (Widgal downloads Ookla's free CLI only after you agree to its terms).
- **Weather:** where your PC is (Windows' own location) or a city you type: temperature, feels like, sky, today's range, wind, humidity, rain. Click it to open the Windows Weather app; right-click to refresh.
- **Drives:** your USB drives. Right-click to eject them all safely at once.
- **Calculator:** a small one on the desktop.

## Where it shows

- **Desktop:** cards you drag anywhere, in six shapes (list, big number, compact, tiles, strip, free).
- **Taskbar:** small widgets beside the clock.
- **Lock screen (optional):** **Settings › Install** adds Widgal 1-3 to Windows' lock screen widgets, with one administrator approval. **Remove** takes them away.
- **iPhone:** up to eight templates as a Home Screen widget, made for you by Claude.

## Your iPhone widget, made by Claude

1. Make a free [Cloudflare](https://dash.cloudflare.com/sign-up) account and an API token from the template **Edit Cloudflare Workers**.
2. In Widgal, open the phone icon, paste the token and press **Set up**. Widgal creates a tiny private feed in *your* Cloudflare account (free plan) and does not keep the token.
3. Pick **iPhone 1-8** for the templates you want on the phone.
4. Press **Copy text for Claude** and paste it into the [Claude app](https://claude.ai/download) on your iPhone. The free plan is enough: Claude builds the widget, and it refreshes by itself.

Your numbers go from your PC to your own Cloudflare account and to your phone, nowhere else.

## Widgal for Mac

[Download Widgal-Mac.dmg](https://github.com/ibnkabed/widgal-desktop/releases/latest/download/Widgal-Mac.dmg), open it and drag **Widgal** to **Applications**. It needs macOS 14 Sonoma or later, on Apple silicon or Intel.

Widgal is free and not signed with a paid Apple developer account, so the first time macOS says it can't check it: open **System Settings › Privacy & Security**, scroll down and press **Open Anyway** beside Widgal. You only do this once.

- **Menu bar:** Widgal lives in the menu bar (no Dock icon) and shows the numbers you pick beside its icon: CPU, RAM, today's top download speed, the speed now, or the temperature. Click it for the panel: Device, Net with the last 10 minutes, Weather, your drives (eject them all at once) and a calculator.
- **Desktop widgets:** right-click the desktop, choose **Edit Widgets** and add **Widgal Device** or **Widgal Weather**. To show another city's weather, right-click the widget and choose **Edit "Widgal Weather"**.
- **Weather:** your Mac's location (macOS asks once) or a city you type in Settings.
- **Open at login** is a switch in Settings.

Left out on the Mac, because macOS has no place or reading for them: the lock screen widgets, the iPhone feed's setup (do it from Widgal on a PC), Speedtest, Bluetooth batteries and the GPU's memory (the Mac shows how busy the GPU is instead). Heat is macOS's own thermal state (Cool, Warm, Hot, Critical), since Macs give apps no temperature reading.

<p align="center"><img src=".github/readme/window.png" width="380" alt="Widgal's window"></p>

## Needs

Windows 11 (64-bit). The lock screen widgets need Windows 11 and Microsoft's free Windows App Runtime 1.8. On a Mac: macOS 14 Sonoma or later.

## Source

This repository is the full source of `Widgal.exe`, in C# for the .NET Framework that ships with Windows: `src/` the program, `provider/` the lock screen widget provider, `worker/` the iPhone feed's Cloudflare Worker, `tools/make_art.py` the icons, `site/` the page at widgal.pages.dev, `mac/` Widgal for Mac in Swift (SwiftUI and WidgetKit, built and tested on a GitHub macOS runner by `.github/workflows/mac.yml`).

Build with the compiler Windows already has, nothing to install:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File provider\pack.ps1   # optional: the lock screen package (needs the Windows SDK)
pwsh -NoProfile -File build.ps1                                          # makes bin\Widgal.exe
```

Tests: `Widgal.exe --test-phone out.txt`, `--test-net out.txt`, `--test-taskbar out.txt`, `--test-read out.txt` (reads this PC once), and `--shots <folder>` (renders the widgets and the window to PNG).

## Support

A problem or a question? Write on the [support page](https://ibnkabed-support.pages.dev/?app=widgal&lang=en), or choose Support in the app.

## License

GPL-3.0-or-later (see `LICENSE` and `NOTICE`). Copyright (c) 2026 IbnKabed
