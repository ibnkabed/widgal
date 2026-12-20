// Widgal for Mac: what the Mac reports about itself, read with the system's own calls (no helper, no root).
// Shared by the menu bar app and the desktop widgets. Copyright (c) 2026 IbnKabed. GPL-3.0-or-later.
import AppKit
import Darwin
import Foundation
import IOKit
import IOKit.ps

/// One value a widget can show, like a field of the Windows version: a label, its value, a detail and a level.
struct Field: Identifiable, Hashable {
    let id: String
    let label: String
    let value: String
    var detail: String = ""
    var level: Level = .none

    enum Level: String { case none, ok, warn, bad }
}

// MARK: - Device

enum Device {
    /// CPU load in percent between two calls of `sample` (the first call returns nil).
    final class CPUMeter {
        private var last: host_cpu_load_info?

        func sample() -> Double? {
            var info = host_cpu_load_info()
            var count = mach_msg_type_number_t(MemoryLayout<host_cpu_load_info>.stride / MemoryLayout<integer_t>.stride)
            let result = withUnsafeMutablePointer(to: &info) {
                $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                    host_statistics(mach_host_self(), HOST_CPU_LOAD_INFO, $0, &count)
                }
            }
            guard result == KERN_SUCCESS else { return nil }
            defer { last = info }
            guard let before = last else { return nil }
            let user = Double(info.cpu_ticks.0 &- before.cpu_ticks.0)
            let system = Double(info.cpu_ticks.1 &- before.cpu_ticks.1)
            let idle = Double(info.cpu_ticks.2 &- before.cpu_ticks.2)
            let nice = Double(info.cpu_ticks.3 &- before.cpu_ticks.3)
            let total = user + system + idle + nice
            return total > 0 ? (user + system + nice) / total * 100 : nil
        }
    }

    /// Memory in use the way Activity Monitor counts it: app memory, wired and compressed.
    static func memory() -> (used: Double, total: Double)? {
        var stats = vm_statistics64()
        var count = mach_msg_type_number_t(MemoryLayout<vm_statistics64>.stride / MemoryLayout<integer_t>.stride)
        let result = withUnsafeMutablePointer(to: &stats) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                host_statistics64(mach_host_self(), HOST_VM_INFO64, $0, &count)
            }
        }
        guard result == KERN_SUCCESS else { return nil }
        let page = Double(vm_kernel_page_size)
        let app = Double(stats.internal_page_count) - Double(stats.purgeable_count)
        let used = (app + Double(stats.wire_count) + Double(stats.compressor_page_count)) * page
        return (used / 1_073_741_824, Double(ProcessInfo.processInfo.physicalMemory) / 1_073_741_824)
    }

    /// The graphics processor's load from its own statistics in the I/O registry (Apple silicon and AMD).
    static func gpuPercent() -> Int? {
        var iterator = io_iterator_t()
        guard IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching("IOAccelerator"), &iterator) == KERN_SUCCESS else { return nil }
        defer { IOObjectRelease(iterator) }
        var best: Int?
        var service = IOIteratorNext(iterator)
        while service != 0 {
            if let stats = IORegistryEntryCreateCFProperty(service, "PerformanceStatistics" as CFString, kCFAllocatorDefault, 0)?
                .takeRetainedValue() as? [String: Any],
               let busy = stats["Device Utilization %"] as? Int {
                best = max(best ?? 0, busy)
            }
            IOObjectRelease(service)
            service = IOIteratorNext(iterator)
        }
        return best
    }

    static func disk() -> (free: Double, total: Double)? {
        let keys: Set<URLResourceKey> = [.volumeAvailableCapacityForImportantUsageKey, .volumeTotalCapacityKey]
        guard let values = try? URL(fileURLWithPath: "/").resourceValues(forKeys: keys),
              let total = values.volumeTotalCapacity else { return nil }
        let free = Double(values.volumeAvailableCapacityForImportantUsage ?? 0)
        return (free / 1_000_000_000, Double(total) / 1_000_000_000)
    }

    struct Battery { let percent: Int; let plugged: Bool; let minutesLeft: Int? }

    static func battery() -> Battery? {
        guard let info = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
              let list = IOPSCopyPowerSourcesList(info)?.takeRetainedValue() as? [CFTypeRef] else { return nil }
        for source in list {
            guard let d = IOPSGetPowerSourceDescription(info, source)?.takeUnretainedValue() as? [String: Any],
                  (d[kIOPSTypeKey] as? String) == kIOPSInternalBatteryType,
                  let now = d[kIOPSCurrentCapacityKey] as? Int, let max = d[kIOPSMaxCapacityKey] as? Int, max > 0 else { continue }
            let plugged = (d[kIOPSPowerSourceStateKey] as? String) == kIOPSACPowerValue
            let left = d[kIOPSTimeToEmptyKey] as? Int
            return Battery(percent: now * 100 / max, plugged: plugged, minutesLeft: (left ?? -1) > 0 ? left : nil)
        }
        return nil
    }

    static func uptime() -> TimeInterval? {
        var boot = timeval()
        var size = MemoryLayout<timeval>.stride
        var mib: [Int32] = [CTL_KERN, KERN_BOOTTIME]
        guard sysctl(&mib, 2, &boot, &size, nil, 0) == 0, boot.tv_sec > 0 else { return nil }
        return Date().timeIntervalSince1970 - Double(boot.tv_sec)
    }

    /// The app of yours using the most memory (other users' processes are not readable without root).
    static func topMemory() -> (name: String, gb: Double)? {
        let count = proc_listallpids(nil, 0)
        guard count > 0 else { return nil }
        var pids = [pid_t](repeating: 0, count: Int(count) + 16)
        let found = pids.withUnsafeMutableBytes { proc_listallpids($0.baseAddress, Int32($0.count)) }
        var best: (pid_t, UInt64) = (0, 0)
        for pid in pids.prefix(Int(max(found, 0))) where pid > 0 {
            var info = proc_taskinfo()
            let size = Int32(MemoryLayout<proc_taskinfo>.stride)
            if proc_pidinfo(pid, PROC_PIDTASKINFO, 0, &info, size) == size, info.pti_resident_size > best.1 {
                best = (pid, info.pti_resident_size)
            }
        }
        guard best.0 > 0 else { return nil }
        var name = NSRunningApplication(processIdentifier: best.0)?.localizedName ?? ""
        if name.isEmpty {
            var buffer = [CChar](repeating: 0, count: 256)
            proc_name(best.0, &buffer, UInt32(buffer.count))
            name = String(cString: buffer)
        }
        return (name.isEmpty ? "pid \(best.0)" : name, Double(best.1) / 1_073_741_824)
    }

    static func levelOf(percent: Double, warn: Double = 75, bad: Double = 90) -> Field.Level {
        percent >= bad ? .bad : percent >= warn ? .warn : .ok
    }

    static func duration(_ seconds: TimeInterval) -> String {
        let minutes = Int(seconds) / 60, hours = minutes / 60, days = hours / 24
        return days > 0 ? "\(days)d \(hours % 24)h" : hours > 0 ? "\(hours)h \(minutes % 60)m" : "\(minutes)m"
    }

    /// Every device field, like the Windows version's Device app (cpu is the meter's last reading).
    static func fields(cpu: Double?, includeTop: Bool = true) -> [Field] {
        var out: [Field] = []
        if let cpu { out.append(Field(id: "cpu", label: "CPU", value: "\(Int(cpu.rounded()))%", detail: "Processor load", level: levelOf(percent: cpu))) }
        if let m = memory() {
            out.append(Field(id: "ram", label: "RAM", value: String(format: "%.1f GB", m.used),
                             detail: String(format: "in use of %.0f GB", m.total), level: levelOf(percent: m.used / m.total * 100, warn: 85, bad: 95)))
        }
        if let gpu = gpuPercent() { out.append(Field(id: "gpu", label: "GPU", value: "\(gpu)%", detail: "Graphics load", level: levelOf(percent: Double(gpu)))) }
        let thermal = ProcessInfo.processInfo.thermalState
        let heat: (String, Field.Level) = switch thermal {
        case .nominal: ("Cool", .ok)
        case .fair: ("Warm", .ok)
        case .serious: ("Hot", .warn)
        case .critical: ("Too hot", .bad)
        @unknown default: ("—", .none)
        }
        out.append(Field(id: "heat", label: "Heat", value: heat.0, detail: "macOS thermal state", level: heat.1))
        if let d = disk() {
            out.append(Field(id: "disk", label: "Disk", value: String(format: "%.0f GB", d.free), detail: String(format: "free of %.0f GB", d.total),
                             level: d.free / d.total < 0.1 ? .warn : .ok))
        }
        if let b = battery() {
            let left = b.minutesLeft.map { " · \(Device.duration(Double($0) * 60)) left" } ?? ""
            out.append(Field(id: "battery", label: "Battery", value: "\(b.percent)%", detail: (b.plugged ? "Plugged in" : "On battery") + left,
                             level: !b.plugged && b.percent <= 15 ? .bad : !b.plugged && b.percent <= 30 ? .warn : .ok))
        }
        if includeTop, let top = topMemory() {
            out.append(Field(id: "top", label: "Top RAM", value: top.name, detail: String(format: "%.1f GB", top.gb)))
        }
        if let up = uptime() { out.append(Field(id: "uptime", label: "Uptime", value: duration(up), detail: "Since the Mac started")) }
        return out
    }
}

// MARK: - Net

/// Bytes received by every network interface but the loopback, from the routing table's 64-bit counters.
enum Net {
    static func receivedBytes() -> UInt64? {
        var mib: [Int32] = [CTL_NET, PF_ROUTE, 0, 0, NET_RT_IFLIST2, 0]
        var length = 0
        guard sysctl(&mib, 6, nil, &length, nil, 0) == 0, length > 0 else { return nil }
        var buffer = [UInt8](repeating: 0, count: length)
        guard sysctl(&mib, 6, &buffer, &length, nil, 0) == 0 else { return nil }
        var total: UInt64 = 0
        var offset = 0
        buffer.withUnsafeBytes { raw in
            while offset + MemoryLayout<if_msghdr>.size <= length {
                let header = raw.loadUnaligned(fromByteOffset: offset, as: if_msghdr.self)
                if Int32(header.ifm_type) == RTM_IFINFO2, offset + MemoryLayout<if_msghdr2>.size <= length {
                    let full = raw.loadUnaligned(fromByteOffset: offset, as: if_msghdr2.self)
                    if full.ifm_flags & IFF_LOOPBACK == 0 { total &+= full.ifm_data.ifi_ibytes }
                }
                guard header.ifm_msglen > 0 else { break }
                offset += Int(header.ifm_msglen)
            }
        }
        return total
    }

    /// Download speed in megabits per second over about `seconds`.
    static func measure(seconds: Double = 1) -> Double? {
        guard let a = receivedBytes() else { return nil }
        let start = Date()
        Thread.sleep(forTimeInterval: seconds)
        guard let b = receivedBytes() else { return nil }
        return Double(b &- a) * 8 / 1_000_000 / Date().timeIntervalSince(start)
    }

    static func mbps(_ value: Double) -> String {
        value >= 100 ? String(format: "%.0f Mbps", value) : value >= 10 ? String(format: "%.0f Mbps", value) : String(format: "%.1f Mbps", value)
    }
}

// MARK: - Weather

/// The weather from Open-Meteo (free, no key, no account), for a city the user types or the Mac's location.
enum Weather {
    struct Now: Codable {
        var place: String
        var temp: Double
        var feels: Double
        var humidity: Int
        var wind: Double
        var code: Int
        var rain: Double
        var high: Double
        var low: Double
        var rainChance: Int
        var fahrenheit: Bool
        var at: Date
    }

    static func geocode(_ city: String) async throws -> (lat: Double, lon: Double, place: String) {
        var parts = URLComponents(string: "https://geocoding-api.open-meteo.com/v1/search")!
        parts.queryItems = [URLQueryItem(name: "name", value: city), URLQueryItem(name: "count", value: "1"),
                            URLQueryItem(name: "language", value: "en")]
        let (data, _) = try await URLSession.shared.data(from: parts.url!)
        struct Reply: Decodable { struct Hit: Decodable { let name: String; let latitude: Double; let longitude: Double; let country: String? }; let results: [Hit]? }
        guard let hit = try JSONDecoder().decode(Reply.self, from: data).results?.first else {
            throw NSError(domain: "Widgal", code: 1, userInfo: [NSLocalizedDescriptionKey: "No place called \(city)"])
        }
        return (hit.latitude, hit.longitude, hit.name)
    }

    static func fetch(lat: Double, lon: Double, place: String, fahrenheit: Bool) async throws -> Now {
        let url = URL(string: String(format: "https://api.open-meteo.com/v1/forecast?latitude=%.3f&longitude=%.3f&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code,precipitation&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=1%@",
                                     lat, lon, fahrenheit ? "&temperature_unit=fahrenheit" : ""))!
        var request = URLRequest(url: url)
        request.setValue("Widgal", forHTTPHeaderField: "User-Agent")
        let (data, _) = try await URLSession.shared.data(for: request)
        struct Reply: Decodable {
            struct Current: Decodable {
                let temperature_2m: Double; let apparent_temperature: Double; let relative_humidity_2m: Int
                let wind_speed_10m: Double; let weather_code: Int; let precipitation: Double
            }
            struct Daily: Decodable { let temperature_2m_max: [Double]; let temperature_2m_min: [Double]; let precipitation_probability_max: [Int?] }
            let current: Current; let daily: Daily
        }
        let r = try JSONDecoder().decode(Reply.self, from: data)
        return Now(place: place, temp: r.current.temperature_2m, feels: r.current.apparent_temperature,
                   humidity: r.current.relative_humidity_2m, wind: r.current.wind_speed_10m, code: r.current.weather_code,
                   rain: r.current.precipitation, high: r.daily.temperature_2m_max.first ?? r.current.temperature_2m,
                   low: r.daily.temperature_2m_min.first ?? r.current.temperature_2m,
                   rainChance: (r.daily.precipitation_probability_max.first ?? 0) ?? 0, fahrenheit: fahrenheit, at: Date())
    }

    /// The sky in words, from the WMO weather code.
    static func sky(_ code: Int) -> String {
        switch code {
        case 0: "Clear"
        case 1: "Mostly clear"
        case 2: "Partly cloudy"
        case 3: "Cloudy"
        case 45, 48: "Fog"
        case 51, 53, 55, 56, 57: "Drizzle"
        case 61, 63, 65, 66, 67, 80, 81, 82: "Rain"
        case 71, 73, 75, 77, 85, 86: "Snow"
        case 95, 96, 99: "Thunderstorm"
        default: "—"
        }
    }

    static func symbol(_ code: Int) -> String {
        switch code {
        case 0, 1: "sun.max.fill"
        case 2: "cloud.sun.fill"
        case 3: "cloud.fill"
        case 45, 48: "cloud.fog.fill"
        case 51...67, 80...82: "cloud.rain.fill"
        case 71...77, 85, 86: "cloud.snow.fill"
        case 95...99: "cloud.bolt.rain.fill"
        default: "cloud.fill"
        }
    }

    static func degrees(_ v: Double) -> String { "\(Int(v.rounded()))°" }

    static func fields(_ now: Now) -> [Field] {
        [Field(id: "temp", label: "Temp", value: degrees(now.temp), detail: now.place),
         Field(id: "feels", label: "Feels like", value: degrees(now.feels)),
         Field(id: "sky", label: "Sky", value: sky(now.code)),
         Field(id: "range", label: "Today", value: "\(degrees(now.low)) – \(degrees(now.high))"),
         Field(id: "wind", label: "Wind", value: "\(Int(now.wind.rounded())) km/h"),
         Field(id: "humidity", label: "Humidity", value: "\(now.humidity)%"),
         Field(id: "rain", label: "Rain", value: "\(now.rainChance)%", detail: "Chance today")]
    }
}
