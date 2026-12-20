// Widgal for Mac: the readings the menu bar and its panel show, refreshed while the app runs.
// Copyright (c) 2026 IbnKabed. GPL-3.0-or-later.
import AppKit
import CoreLocation
import Foundation
import SwiftUI

/// What the user chose, kept in the app's own preferences.
final class Prefs: ObservableObject {
    static let shared = Prefs()
    private let defaults = UserDefaults.standard

    /// The fields the menu bar shows beside the icon, like the Windows taskbar widgets.
    static let menuChoices: [(id: String, label: String)] = [
        ("cpu", "CPU"), ("ram", "RAM"), ("gpu", "GPU"), ("disk", "Disk"), ("battery", "Battery"),
        ("net", "Download now"), ("nettop", "Today's top download"), ("temp", "Temperature")]

    @Published var menuFields: [String] { didSet { defaults.set(menuFields, forKey: "menuFields") } }
    @Published var city: String { didSet { defaults.set(city, forKey: "city") } }
    @Published var fahrenheit: Bool { didSet { defaults.set(fahrenheit, forKey: "fahrenheit") } }
    @Published var openAtLogin: Bool { didSet { defaults.set(openAtLogin, forKey: "openAtLogin"); LoginItem.set(openAtLogin) } }

    init() {
        menuFields = defaults.stringArray(forKey: "menuFields") ?? ["cpu", "net"]
        city = defaults.string(forKey: "city") ?? ""
        fahrenheit = defaults.bool(forKey: "fahrenheit")
        openAtLogin = defaults.object(forKey: "openAtLogin") as? Bool ?? true
    }
}

/// Opens Widgal at login through a LaunchAgent in the user's own Library (no administrator rights).
enum LoginItem {
    static let id = "io.github.ibnkabed.widgal"
    static var file: URL { FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/LaunchAgents/\(id).plist") }

    static func set(_ on: Bool) {
        guard Bundle.main.bundlePath.hasSuffix(".app") else { return }
        if !on { try? FileManager.default.removeItem(at: file); return }
        let agent: [String: Any] = ["Label": id, "ProgramArguments": [Bundle.main.executablePath ?? ""], "RunAtLoad": true,
                                    "ProcessType": "Interactive"]
        guard let data = try? PropertyListSerialization.data(fromPropertyList: agent, format: .xml, options: 0) else { return }
        if (try? Data(contentsOf: file)) != data {
            try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? data.write(to: file)
        }
    }
}

@MainActor
final class Model: NSObject, ObservableObject, CLLocationManagerDelegate {
    static let shared = Model()

    @Published var device: [Field] = []
    @Published var netNow: Double = 0
    @Published var netTop: Double = 0
    @Published var netHistory: [Double] = []
    @Published var weather: Weather.Now?
    @Published var weatherNote = ""
    @Published var drives: [Drives.Volume] = []
    @Published var readAt = Date()

    private let cpu = Device.CPUMeter()
    private var lastBytes: (UInt64, Date)?
    private var timer: Timer?
    private var ticks = 0
    private var weatherAsked = Date.distantPast
    private let location = CLLocationManager()
    private var located: CLLocation?
    let settings = Prefs.shared

    override init() {
        super.init()
        let day = Calendar.current.startOfDay(for: Date()).timeIntervalSince1970
        if UserDefaults.standard.double(forKey: "netTopDay") == day { netTop = UserDefaults.standard.double(forKey: "netTop") }
        location.delegate = self
    }

    func start() {
        _ = cpu.sample()
        tick()
        timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { _ in Task { @MainActor in Model.shared.tick() } }
        refreshWeather(force: true)
    }

    /// Every second: the network speed; every 5 seconds: the device; every 30 minutes: the weather.
    func tick() {
        ticks += 1
        if let bytes = Net.receivedBytes() {
            let now = Date()
            if let last = lastBytes, now > last.1 {
                netNow = Double(bytes &- last.0) * 8 / 1_000_000 / now.timeIntervalSince(last.1)
                netHistory.append(netNow)
                if netHistory.count > 600 { netHistory.removeFirst(netHistory.count - 600) }   // the last 10 minutes
                let day = Calendar.current.startOfDay(for: now).timeIntervalSince1970
                if UserDefaults.standard.double(forKey: "netTopDay") != day { netTop = 0 }
                if netNow > netTop {
                    netTop = netNow
                    UserDefaults.standard.set(day, forKey: "netTopDay")
                    UserDefaults.standard.set(netTop, forKey: "netTop")
                }
            }
            lastBytes = (bytes, now)
        }
        if ticks % 5 == 1 { readDevice() }
        if Date().timeIntervalSince(weatherAsked) > 30 * 60 { refreshWeather() }
    }

    func readDevice() {
        device = Device.fields(cpu: cpu.sample())
        drives = Drives.list()
        readAt = Date()
    }

    var menuText: String {
        settings.menuFields.compactMap { id -> String? in
            switch id {
            case "net": return "↓ " + Net.mbps(netNow)
            case "nettop": return "⇣ " + Net.mbps(netTop)
            case "temp": return weather.map { Weather.degrees($0.temp) }
            default: return device.first { $0.id == id }.map { "\($0.label) \($0.value)" }
            }
        }.joined(separator: "  ")
    }

    func refreshWeather(force: Bool = false) {
        guard force || Date().timeIntervalSince(weatherAsked) > 30 * 60 else { return }
        weatherAsked = Date()
        let city = settings.city.trimmingCharacters(in: .whitespaces), fahrenheit = settings.fahrenheit
        if city.isEmpty, located == nil {
            if location.authorizationStatus == .notDetermined { location.requestWhenInUseAuthorization() }
            location.requestLocation()
            if weather == nil { weatherNote = "Type a city in Settings, or allow Location for Widgal." }
            return
        }
        let here = located
        Task {
            do {
                let place: (lat: Double, lon: Double, place: String)
                if !city.isEmpty { place = try await Weather.geocode(city) }
                else if let here { place = (here.coordinate.latitude, here.coordinate.longitude, "Your location") }
                else { return }
                self.weather = try await Weather.fetch(lat: place.lat, lon: place.lon, place: place.place, fahrenheit: fahrenheit)
                self.weatherNote = ""
            } catch {
                self.weatherNote = error.localizedDescription
                self.weatherAsked = Date().addingTimeInterval(-25 * 60)    // try again in 5 minutes
            }
        }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        Task { @MainActor in
            self.located = locations.last
            self.refreshWeather(force: true)
        }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didFailWithError error: Error) {}

    nonisolated func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        Task { @MainActor in
            if manager.authorizationStatus == .authorizedAlways { manager.requestLocation() }
        }
    }
}

/// External drives, and ejecting them all at once (the Windows version's Drives app).
enum Drives {
    struct Volume: Identifiable, Hashable { let id: URL; let name: String; let free: Double; let total: Double }

    static func list() -> [Volume] {
        let keys: [URLResourceKey] = [.volumeNameKey, .volumeIsEjectableKey, .volumeIsRemovableKey, .volumeIsInternalKey,
                                      .volumeAvailableCapacityKey, .volumeTotalCapacityKey]
        let urls = FileManager.default.mountedVolumeURLs(includingResourceValuesForKeys: keys, options: [.skipHiddenVolumes]) ?? []
        return urls.compactMap { url in
            guard let v = try? url.resourceValues(forKeys: Set(keys)), url.path != "/",
                  (v.volumeIsEjectable ?? false) || (v.volumeIsRemovable ?? false) || !(v.volumeIsInternal ?? true) else { return nil }
            return Volume(id: url, name: v.volumeName ?? url.lastPathComponent,
                          free: Double(v.volumeAvailableCapacity ?? 0) / 1e9, total: Double(v.volumeTotalCapacity ?? 0) / 1e9)
        }
    }

    /// Ejects every external drive; returns the names macOS refused (a file still open on it).
    static func ejectAll() -> [String] {
        list().compactMap { volume in
            do { try NSWorkspace.shared.unmountAndEjectDevice(at: volume.id); return nil } catch { return volume.name }
        }
    }
}
