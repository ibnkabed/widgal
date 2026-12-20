// Widgal for Mac: your Mac at a glance in the menu bar and on the desktop.
// The menu bar shows what the Windows taskbar widgets show; its panel holds the cards; the desktop widgets come from
// the WidgalWidgets extension. Copyright (c) 2026 IbnKabed. GPL-3.0-or-later.
//
//   Widgal                   the menu bar app
//   Widgal --show-panel      also opens the panel as a window (used to take the screenshot on the build runner)
//   Widgal --selftest        reads this Mac once, prints the result as JSON and exits
//   Widgal --shots <folder>  renders the panel, the cards and the widget faces to PNG and exits
import AppKit
import SwiftUI

@main
enum Main {
    static func main() {
        let args = CommandLine.arguments
        if args.contains("--selftest") { exit(MainActor.assumeIsolated { SelfTest.run() }) }
        if let i = args.firstIndex(of: "--shots"), i + 1 < args.count {
            exit(MainActor.assumeIsolated { SelfTest.shots(URL(fileURLWithPath: args[i + 1])) })
        }
        WidgalApp.main()
    }
}

struct WidgalApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var delegate
    @ObservedObject var model = Model.shared

    var body: some Scene {
        MenuBarExtra {
            Panel()
        } label: {
            HStack(spacing: 4) {
                Image("MenuIcon")
                if !model.menuText.isEmpty { Text(model.menuText).monospacedDigit() }
            }
        }
        .menuBarExtraStyle(.window)
    }
}

enum AppActions {
    private static var settingsWindow: NSWindow?

    @MainActor static func openSettings() {
        if settingsWindow == nil {
            let window = NSWindow(contentViewController: NSHostingController(rootView: SettingsView()))
            window.title = "Widgal Settings"
            window.styleMask = [.titled, .closable]
            window.isReleasedWhenClosed = false
            settingsWindow = window
        }
        NSApp.activate(ignoringOtherApps: true)
        settingsWindow?.center()
        settingsWindow?.makeKeyAndOrderFront(nil)
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    private var panelWindow: NSWindow?

    func applicationDidFinishLaunching(_ notification: Notification) {
        MainActor.assumeIsolated {
            LoginItem.set(Prefs.shared.openAtLogin)
            Model.shared.start()
            if CommandLine.arguments.contains("--show-panel") {
                let window = NSWindow(contentViewController: NSHostingController(rootView: Panel()))
                window.title = "Widgal"
                window.styleMask = [.titled, .closable]
                window.isReleasedWhenClosed = false
                window.center()
                window.makeKeyAndOrderFront(nil)
                NSApp.activate(ignoringOtherApps: true)
                panelWindow = window
            }
            if CommandLine.arguments.contains("--show-settings") {
                AppActions.openSettings()
            }
        }
    }
}

/// The build's own checks, run on the macOS runner.
@MainActor
enum SelfTest {
    static func run() -> Int32 {
        let cpu = Device.CPUMeter()
        _ = cpu.sample()
        Thread.sleep(forTimeInterval: 1)
        let fields = Device.fields(cpu: cpu.sample())
        var out: [String: Any] = Dictionary(uniqueKeysWithValues: fields.map { ($0.id, $0.value) })
        out["net"] = Net.measure(seconds: 1).map { Net.mbps($0) } ?? "none"
        out["drives"] = Drives.list().map(\.name)
        let done = DispatchSemaphore(value: 0)
        let answer = Box<String>("error: no answer")
        Task.detached {
            do {
                let place = try await Weather.geocode("Riyadh")
                let now = try await Weather.fetch(lat: place.lat, lon: place.lon, place: place.place, fahrenheit: false)
                answer.value = "\(place.place) \(Weather.degrees(now.temp)) \(Weather.sky(now.code))"
            } catch { answer.value = "error: \(error.localizedDescription)" }
            done.signal()
        }
        _ = done.wait(timeout: .now() + 30)
        out["weather"] = answer.value
        let needed = ["cpu", "ram", "disk", "uptime", "heat"]
        out["ok"] = needed.allSatisfy { out[$0] != nil } && (out["weather"] as? String)?.hasPrefix("error") == false
        let data = try? JSONSerialization.data(withJSONObject: out, options: [.prettyPrinted, .sortedKeys])
        print(String(data: data ?? Data(), encoding: .utf8) ?? "{}")
        return out["ok"] as? Bool == true ? 0 : 1
    }

    /// Renders the widget faces with this Mac's real readings (the panel and settings are real windows the runner shoots).
    static func shots(_ folder: URL) -> Int32 {
        _ = NSApplication.shared
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let cpu = Device.CPUMeter()
        _ = cpu.sample()
        Thread.sleep(forTimeInterval: 1)
        let model = Model.shared
        model.device = Device.fields(cpu: cpu.sample())
        model.netNow = Net.measure(seconds: 1) ?? 0
        model.netTop = max(model.netTop, model.netNow)
        model.netHistory = (0..<120).map { i in model.netNow * (0.6 + 0.4 * sin(Double(i) / 9)) }
        model.drives = Drives.list()
        let done = DispatchSemaphore(value: 0)
        let answer = Box<Weather.Now?>(nil)
        Task.detached {
            if let place = try? await Weather.geocode("Riyadh") {
                answer.value = try? await Weather.fetch(lat: place.lat, lon: place.lon, place: place.place, fahrenheit: false)
            }
            done.signal()
        }
        _ = done.wait(timeout: .now() + 30)
        let weather = answer.value
        model.weather = weather
        var failed = 0
        func save<V: View>(_ view: V, _ name: String) {
            let renderer = ImageRenderer(content: view.environment(\.colorScheme, .dark))
            renderer.scale = 2
            guard let image = renderer.cgImage,
                  let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]) else { failed += 1; return }
            do { try png.write(to: folder.appendingPathComponent(name)) } catch { failed += 1 }
        }
        save(DeviceWidgetFace(fields: model.device, large: true).frame(width: 329, height: 155).background(Theme.card), "widget-device.png")
        if let weather { save(WeatherWidgetFace(now: weather, note: "").frame(width: 155, height: 155).background(Theme.card), "widget-weather.png") }
        print("shots: \(failed == 0 ? "ok" : "\(failed) failed") in \(folder.path)")
        return failed == 0 ? 0 : 1
    }
}

/// A value a background task fills in for the caller that waits for it.
final class Box<T>: @unchecked Sendable {
    var value: T
    init(_ value: T) { self.value = value }
}
