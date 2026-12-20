// Widgal's desktop widgets for macOS (WidgetKit): Device and Weather. Each widget reads the Mac itself, inside its
// own sandbox, so it needs nothing from the app while it runs. Copyright (c) 2026 IbnKabed. GPL-3.0-or-later.
import AppIntents
import SwiftUI
import WidgetKit

@main
struct WidgalWidgets: WidgetBundle {
    var body: some Widget {
        DeviceWidget()
        WeatherWidget()
    }
}

// MARK: - Device

struct DeviceEntry: TimelineEntry {
    let date: Date
    let fields: [Field]
}

struct DeviceProvider: TimelineProvider {
    func placeholder(in context: Context) -> DeviceEntry {
        DeviceEntry(date: Date(), fields: [Field(id: "cpu", label: "CPU", value: "12%", level: .ok),
                                           Field(id: "ram", label: "RAM", value: "9.4 GB", level: .ok),
                                           Field(id: "gpu", label: "GPU", value: "8%", level: .ok),
                                           Field(id: "heat", label: "Heat", value: "Cool", level: .ok),
                                           Field(id: "disk", label: "Disk", value: "212 GB", level: .ok),
                                           Field(id: "battery", label: "Battery", value: "86%", level: .ok)])
    }

    func getSnapshot(in context: Context, completion: @escaping (DeviceEntry) -> Void) {
        completion(context.isPreview ? placeholder(in: context) : read())
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<DeviceEntry>) -> Void) {
        completion(Timeline(entries: [read()], policy: .after(Date().addingTimeInterval(5 * 60))))
    }

    private func read() -> DeviceEntry {
        let meter = Device.CPUMeter()
        _ = meter.sample()
        Thread.sleep(forTimeInterval: 0.5)
        return DeviceEntry(date: Date(), fields: Device.fields(cpu: meter.sample(), includeTop: false))
    }
}

struct DeviceWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "io.github.ibnkabed.widgal.device", provider: DeviceProvider()) { entry in
            DeviceView(entry: entry)
        }
        .configurationDisplayName("Device")
        .description("CPU, memory, graphics, heat, disk and battery.")
        .supportedFamilies([.systemSmall, .systemMedium])
    }
}

struct DeviceView: View {
    let entry: DeviceEntry
    @Environment(\.widgetFamily) var family

    var body: some View {
        DeviceWidgetFace(fields: entry.fields, large: family != .systemSmall)
            .containerBackground(Theme.card, for: .widget)
    }
}

// MARK: - Weather

struct WeatherPlace: WidgetConfigurationIntent {
    static var title: LocalizedStringResource = "Weather"
    static var description = IntentDescription("The weather for a city you choose.")

    @Parameter(title: "City", default: "")
    var city: String

    @Parameter(title: "Fahrenheit", default: false)
    var fahrenheit: Bool
}

struct WeatherEntry: TimelineEntry {
    let date: Date
    let now: Weather.Now?
    let note: String
}

struct WeatherProvider: AppIntentTimelineProvider {
    func placeholder(in context: Context) -> WeatherEntry {
        WeatherEntry(date: Date(), now: Weather.Now(place: "Riyadh", temp: 24, feels: 23, humidity: 30, wind: 12, code: 2, rain: 0,
                                                     high: 27, low: 17, rainChance: 0, fahrenheit: false, at: Date()), note: "")
    }

    func snapshot(for configuration: WeatherPlace, in context: Context) async -> WeatherEntry {
        context.isPreview ? placeholder(in: context) : await read(configuration)
    }

    func timeline(for configuration: WeatherPlace, in context: Context) async -> Timeline<WeatherEntry> {
        Timeline(entries: [await read(configuration)], policy: .after(Date().addingTimeInterval(30 * 60)))
    }

    private func read(_ configuration: WeatherPlace) async -> WeatherEntry {
        let city = configuration.city.trimmingCharacters(in: .whitespaces)
        guard !city.isEmpty else { return WeatherEntry(date: Date(), now: nil, note: "Right-click › Edit “Weather” to choose a city.") }
        do {
            let place = try await Weather.geocode(city)
            let now = try await Weather.fetch(lat: place.lat, lon: place.lon, place: place.place, fahrenheit: configuration.fahrenheit)
            return WeatherEntry(date: Date(), now: now, note: "")
        } catch {
            return WeatherEntry(date: Date(), now: nil, note: error.localizedDescription)
        }
    }
}

struct WeatherWidget: Widget {
    var body: some WidgetConfiguration {
        AppIntentConfiguration(kind: "io.github.ibnkabed.widgal.weather", intent: WeatherPlace.self, provider: WeatherProvider()) { entry in
            WeatherWidgetFace(now: entry.now, note: entry.note)
                .containerBackground(Theme.card, for: .widget)
        }
        .configurationDisplayName("Weather")
        .description("Temperature, sky and today's range, from Open-Meteo.")
        .supportedFamilies([.systemSmall])
    }
}
