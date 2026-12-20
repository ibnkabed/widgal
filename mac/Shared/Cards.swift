// Widgal's look, shared by the menu bar panel and the desktop widgets: the Windows version's dark cards and tiles,
// its green, yellow and red levels. Copyright (c) 2026 IbnKabed. GPL-3.0-or-later.
import SwiftUI

enum Theme {
    static let back = Color(red: 32 / 255, green: 32 / 255, blue: 32 / 255)
    static let card = Color(red: 38 / 255, green: 38 / 255, blue: 38 / 255)
    static let tile = Color(red: 50 / 255, green: 50 / 255, blue: 50 / 255)
    static let line = Color(red: 62 / 255, green: 62 / 255, blue: 62 / 255)
    static let sub = Color(red: 170 / 255, green: 170 / 255, blue: 170 / 255)
    static let ok = Color(red: 92 / 255, green: 194 / 255, blue: 143 / 255)
    static let warn = Color(red: 240 / 255, green: 190 / 255, blue: 90 / 255)
    static let bad = Color(red: 239 / 255, green: 125 / 255, blue: 107 / 255)
    static let teal = Color(red: 45 / 255, green: 212 / 255, blue: 191 / 255)

    static func color(_ level: Field.Level) -> Color {
        switch level {
        case .ok: ok
        case .warn: warn
        case .bad: bad
        case .none: .white
        }
    }
}

/// A card with a title, like a desktop template of the Windows version.
struct Card<Content: View>: View {
    let title: String
    var trailing: AnyView? = nil
    @ViewBuilder let content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text(title).font(.system(size: 15, weight: .semibold)).foregroundStyle(.white)
                Spacer()
                if let trailing { trailing }
            }
            content
        }
        .padding(14)
        .background(Theme.card, in: RoundedRectangle(cornerRadius: 12))
        .overlay(RoundedRectangle(cornerRadius: 12).stroke(Theme.line.opacity(0.6), lineWidth: 1))
    }
}

/// One field as a tile: its label above, its value large in its level's colour.
struct Tile: View {
    let field: Field
    var valueSize: CGFloat = 20

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(field.label).font(.system(size: 11)).foregroundStyle(Theme.sub).lineLimit(1)
            Text(field.value).font(.system(size: valueSize, weight: .semibold)).foregroundStyle(Theme.color(field.level))
                .lineLimit(1).minimumScaleFactor(0.5)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 10).padding(.vertical, 8)
        .background(Theme.tile, in: RoundedRectangle(cornerRadius: 8))
        .help(field.detail)
    }
}

struct TileGrid: View {
    let fields: [Field]
    var columns = 3
    var valueSize: CGFloat = 20

    var body: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 8), count: columns), spacing: 8) {
            ForEach(fields) { Tile(field: $0, valueSize: valueSize) }
        }
    }
}

/// A label and its value on one line, for the list style.
struct Row: View {
    let field: Field
    var body: some View {
        HStack {
            Text(field.label).foregroundStyle(Theme.sub)
            Spacer()
            Text(field.value).foregroundStyle(Theme.color(field.level)).lineLimit(1)
        }
        .font(.system(size: 13))
    }
}

/// The weather card's face: the temperature large, the sky and today's range under it.
struct WeatherFace: View {
    let now: Weather.Now
    var compact = false

    var body: some View {
        VStack(alignment: .leading, spacing: compact ? 4 : 8) {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                Text(Weather.degrees(now.temp)).font(.system(size: compact ? 34 : 40, weight: .medium)).foregroundStyle(.white)
                Image(systemName: Weather.symbol(now.code)).symbolRenderingMode(.multicolor).font(.system(size: compact ? 20 : 24))
                Spacer(minLength: 0)
            }
            Text(now.place).font(.system(size: 11)).foregroundStyle(Theme.sub).lineLimit(1)
            Row(field: Field(id: "sky", label: "Sky", value: Weather.sky(now.code)))
            Row(field: Field(id: "range", label: "Today", value: "\(Weather.degrees(now.low)) – \(Weather.degrees(now.high))"))
            if !compact {
                Row(field: Field(id: "feels", label: "Feels like", value: Weather.degrees(now.feels)))
                Row(field: Field(id: "rain", label: "Rain", value: "\(now.rainChance)%"))
            }
        }
    }
}

/// The last minutes of download speed as a line, the Net widget's history.
struct Sparkline: View {
    let values: [Double]

    var body: some View {
        GeometryReader { geo in
            let top = max(values.max() ?? 1, 1)
            Path { path in
                guard values.count > 1 else { return }
                for (i, v) in values.enumerated() {
                    let point = CGPoint(x: geo.size.width * CGFloat(i) / CGFloat(values.count - 1),
                                        y: geo.size.height * (1 - CGFloat(v / top)))
                    i == 0 ? path.move(to: point) : path.addLine(to: point)
                }
            }
            .stroke(Theme.teal, style: StrokeStyle(lineWidth: 1.5, lineJoin: .round))
        }
        .background(Theme.tile, in: RoundedRectangle(cornerRadius: 6))
    }
}
