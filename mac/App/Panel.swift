// Widgal for Mac: the panel under the menu bar icon (Device, Net, Weather, Drives, Calculator) and Settings.
// Copyright (c) 2026 IbnKabed. GPL-3.0-or-later.
import AppKit
import SwiftUI

/// The height a window may take: a Mac set to larger text leaves less than the panel's own (WIDGAL_ROOM: another room, for the build's check).
@MainActor func fitting(_ height: CGFloat) -> CGFloat {
    let room = ProcessInfo.processInfo.environment["WIDGAL_ROOM"].flatMap(Double.init).map { CGFloat($0) }
    return min(height, (room ?? NSScreen.main?.visibleFrame.height ?? height) - 28)
}

struct Panel: View {
    @ObservedObject var model = Model.shared
    @State private var ejectNote = ""
    @State private var showCalc = false

    var body: some View {
        VStack(spacing: 10) {
            HStack {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 22, height: 22)
                Text("Widgal").font(.system(size: 18, weight: .semibold)).foregroundStyle(.white)
                Spacer()
                Button { showCalc.toggle() } label: { Image(systemName: "plus.forwardslash.minus") }
                    .buttonStyle(.plain).foregroundStyle(showCalc ? Theme.teal : Theme.sub).help("Calculator")
                Button { AppActions.openSettings() } label: { Image(systemName: "gearshape") }
                    .buttonStyle(.plain).foregroundStyle(Theme.sub).help("Settings")
            }
            ScrollView {
                VStack(spacing: 10) {
                    if showCalc { Card(title: "Calculator") { Calculator() } }
                    Card(title: "Device") {
                        TileGrid(fields: model.device.filter { $0.id != "top" && $0.id != "uptime" }, columns: 3)
                        if let top = model.device.first(where: { $0.id == "top" }) {
                            Row(field: Field(id: "top", label: "Top RAM", value: "\(top.value) · \(top.detail)"))
                        }
                        if let up = model.device.first(where: { $0.id == "uptime" }) { Row(field: up) }
                    }
                    Card(title: "Net") {
                        HStack(spacing: 8) {
                            Tile(field: Field(id: "top", label: "Today's top", value: Net.mbps(model.netTop), level: .ok))
                            Tile(field: Field(id: "now", label: "Now", value: Net.mbps(model.netNow)))
                        }
                        Sparkline(values: model.netHistory).frame(height: 46)
                        Text("Download speed, last 10 minutes").font(.system(size: 11)).foregroundStyle(Theme.sub)
                    }
                    weatherCard
                    Card(title: "Drives", trailing: model.drives.isEmpty ? nil : AnyView(
                        Button("Eject all") {
                            let refused = Drives.ejectAll()
                            ejectNote = refused.isEmpty ? "Safe to remove." : "In use: " + refused.joined(separator: ", ")
                            model.readDevice()
                        }.controlSize(.small))) {
                        if model.drives.isEmpty {
                            Text("No external drive").font(.system(size: 13)).foregroundStyle(Theme.sub)
                        }
                        ForEach(model.drives) { d in
                            Row(field: Field(id: d.id.path, label: d.name, value: String(format: "%.0f GB free of %.0f", d.free, d.total)))
                        }
                        if !ejectNote.isEmpty { Text(ejectNote).font(.system(size: 11)).foregroundStyle(Theme.sub) }
                    }
                }
            }
            HStack {
                Text("Read at " + model.readAt.formatted(date: .omitted, time: .standard)).font(.system(size: 11)).foregroundStyle(Theme.sub)
                Spacer()
                Button("Quit Widgal") { NSApp.terminate(nil) }.controlSize(.small)
            }
        }
        .padding(14)
        .frame(width: 380, height: fitting(640))
        .background(Theme.back)
        .environment(\.colorScheme, .dark)
    }

    private var weatherCard: some View {
        Card(title: "Weather", trailing: AnyView(
            Button { model.refreshWeather(force: true) } label: { Image(systemName: "arrow.clockwise") }
                .buttonStyle(.plain).foregroundStyle(Theme.sub).help("Ask again"))) {
            if let now = model.weather {
                WeatherFace(now: now)
                    .contentShape(Rectangle())
                    .onTapGesture { NSWorkspace.shared.open(URL(fileURLWithPath: "/System/Applications/Weather.app")) }
                    .help("Open the Weather app")
            } else {
                Text(model.weatherNote.isEmpty ? "…" : model.weatherNote).font(.system(size: 13)).foregroundStyle(Theme.sub)
            }
        }
    }
}

/// A small calculator, like the Windows version's desktop one.
struct Calculator: View {
    @State private var shown = "0"
    @State private var stored: Double?
    @State private var op: String?
    @State private var fresh = true
    private let keys = [["7", "8", "9", "÷"], ["4", "5", "6", "×"], ["1", "2", "3", "−"], ["C", "0", ".", "+"], ["="]]

    var body: some View {
        VStack(spacing: 6) {
            Text(shown).font(.system(size: 26, weight: .medium, design: .rounded)).foregroundStyle(.white)
                .frame(maxWidth: .infinity, alignment: .trailing).lineLimit(1).minimumScaleFactor(0.4)
            ForEach(keys, id: \.self) { row in
                HStack(spacing: 6) {
                    ForEach(row, id: \.self) { key in
                        Button { press(key) } label: {
                            Text(key).font(.system(size: 16, weight: .medium)).frame(maxWidth: .infinity, minHeight: 30)
                                .foregroundStyle("÷×−+=".contains(key) ? Theme.teal : .white)
                                .background(Theme.tile, in: RoundedRectangle(cornerRadius: 6))
                        }.buttonStyle(.plain)
                    }
                }
            }
        }
    }

    private func press(_ key: String) {
        switch key {
        case "C": shown = "0"; stored = nil; op = nil; fresh = true
        case "÷", "×", "−", "+": stored = apply(); op = key; fresh = true
        case "=": let r = apply(); shown = format(r); stored = nil; op = nil; fresh = true
        case ".": if fresh { shown = "0."; fresh = false } else if !shown.contains(".") { shown += "." }
        default: shown = fresh || shown == "0" ? key : shown + key; fresh = false
        }
    }

    private func apply() -> Double {
        let value = Double(shown) ?? 0
        guard let stored, let op else { return value }
        let r: Double = switch op { case "÷": value == 0 ? .nan : stored / value; case "×": stored * value; case "−": stored - value; default: stored + value }
        shown = format(r)
        return r
    }

    private func format(_ v: Double) -> String {
        v.isNaN || v.isInfinite ? "Error" : v == v.rounded() && abs(v) < 1e15 ? String(Int64(v)) : String(format: "%.10g", v)
    }
}

struct SettingsView: View {
    @ObservedObject var prefs = Prefs.shared

    var body: some View {
        Form {
            Section("Menu bar") {
                ForEach(Prefs.menuChoices, id: \.id) { choice in
                    Toggle(choice.label, isOn: Binding(
                        get: { prefs.menuFields.contains(choice.id) },
                        set: { on in
                            if on { prefs.menuFields.append(choice.id) } else { prefs.menuFields.removeAll { $0 == choice.id } }
                        }))
                }
            }
            Section("Weather") {
                TextField("City (empty: the Mac's location)", text: $prefs.city)
                    .onSubmit { Model.shared.refreshWeather(force: true) }
                Toggle("Fahrenheit", isOn: $prefs.fahrenheit).onChange(of: prefs.fahrenheit) { Model.shared.refreshWeather(force: true) }
            }
            Section("Widgal") {
                Toggle("Open at login", isOn: $prefs.openAtLogin)
                Text("Desktop widgets: right-click the desktop › Edit Widgets, then search for Widgal.")
                    .font(.footnote).foregroundStyle(.secondary)
                Link("Support: report a problem or ask a question", destination: URL(string: "https://ibnkabed-support.pages.dev/?app=widgal&v=\(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "")&os=mac&lang=en")!)
                Text("Widgal \(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "") · Copyright (c) 2026 IbnKabed · GPL-3.0")
                    .font(.footnote).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .frame(width: 420, height: fitting(590))
    }
}
