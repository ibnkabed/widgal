// The desktop widgets' faces, shared so the app can render them for its own checks.
// Copyright (c) 2026 IbnKabed. GPL-3.0-or-later.
import SwiftUI

/// The Device widget: CPU, RAM, GPU, heat, disk and battery as tiles (six on the medium size, four on the small).
struct DeviceWidgetFace: View {
    let fields: [Field]
    var large = false

    var body: some View {
        let order = ["cpu", "ram", "gpu", "heat", "disk", "battery", "uptime"]
        let shown = order.compactMap { id in fields.first { $0.id == id } }.prefix(large ? 6 : 4)
        VStack(alignment: .leading, spacing: 6) {
            Text("Device").font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 6), count: large ? 3 : 2), spacing: 6) {
                ForEach(Array(shown)) { Tile(field: $0, valueSize: large ? 17 : 15) }
            }
        }
        .padding(large ? 12 : 10)
    }
}

/// The Weather widget: the temperature large, the sky and today's range.
struct WeatherWidgetFace: View {
    let now: Weather.Now?
    let note: String

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("Weather").font(.system(size: 13, weight: .semibold)).foregroundStyle(.white)
            if let now {
                WeatherFace(now: now, compact: true)
            } else {
                Spacer()
                Text(note).font(.system(size: 12)).foregroundStyle(Theme.sub)
                Spacer()
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}
