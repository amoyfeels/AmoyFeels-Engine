import Cocoa
import WebKit

final class AppDelegate: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private var window: NSWindow!
    private var webView: WKWebView!
    private var serverProcess: Process?
    private let token: String = {
        var bytes = [UInt8](repeating: 0, count: 16)
        _ = SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes)
        return bytes.map { String(format: "%02x", $0) }.joined()
    }()
    private var port: Int = 5177

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        setupMenuBar()
        setupWindow()
        startHubServerAndLoad()
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        return true
    }

    func applicationWillTerminate(_ notification: Notification) {
        stopServer()
    }

    private func setupMenuBar() {
        let mainMenu = NSMenu()

        let appMenuItem = NSMenuItem()
        mainMenu.addItem(appMenuItem)
        let appMenu = NSMenu()
        appMenu.addItem(NSMenuItem(title: "Quit AmoyFeels Hub", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q"))
        appMenuItem.submenu = appMenu

        let editMenuItem = NSMenuItem()
        mainMenu.addItem(editMenuItem)
        let editMenu = NSMenu(title: "Edit")
        editMenu.addItem(NSMenuItem(title: "Cut", action: #selector(NSText.cut(_:)), keyEquivalent: "x"))
        editMenu.addItem(NSMenuItem(title: "Copy", action: #selector(NSText.copy(_:)), keyEquivalent: "c"))
        editMenu.addItem(NSMenuItem(title: "Paste", action: #selector(NSText.paste(_:)), keyEquivalent: "v"))
        editMenu.addItem(NSMenuItem(title: "Select All", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a"))
        editMenuItem.submenu = editMenu

        let viewMenuItem = NSMenuItem()
        mainMenu.addItem(viewMenuItem)
        let viewMenu = NSMenu(title: "View")
        viewMenu.addItem(NSMenuItem(title: "Reload", action: #selector(reloadPage), keyEquivalent: "r"))
        viewMenuItem.submenu = viewMenu

        NSApp.mainMenu = mainMenu
    }

    @objc private func reloadPage() {
        webView?.reload()
    }

    private func setupWindow() {
        let rect = NSRect(x: 0, y: 0, width: 1400, height: 860)
        window = NSWindow(
            contentRect: rect,
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = "AmoyFeels Hub"
        window.minSize = NSSize(width: 960, height: 600)
        window.appearance = NSAppearance(named: .darkAqua)
        window.backgroundColor = NSColor(red: 0.043, green: 0.071, blue: 0.125, alpha: 1.0)
        window.delegate = self
        window.center()

        let config = WKWebViewConfiguration()
        config.preferences.setValue(true, forKey: "developerExtrasEnabled")
        webView = WKWebView(frame: rect, configuration: config)
        webView.autoresizingMask = [.width, .height]
        webView.setValue(false, forKey: "drawsBackground")
        webView.loadHTMLString(
            """
            <!DOCTYPE html><html><body style="background:#0b1220;color:#9fb2c8;font:-apple-system,sans-serif;display:grid;place-items:center;height:100vh;margin:0">
            <div style="text-align:center"><h2 style="color:#38d0c4;margin:0 0 8px">◈ AmoyFeels Hub</h2><p style="margin:0;font-size:13px">Starting local engine hub…</p></div>
            </body></html>
            """,
            baseURL: nil
        )
        window.contentView = webView
        window.makeKeyAndOrderFront(nil)
    }

    private func findHubBinary() -> (URL, URL)? {
        let fm = FileManager.default
        if let overridePath = ProcessInfo.processInfo.environment["AMOYFEELS_HUB_BIN"],
           fm.isExecutableFile(atPath: overridePath) {
            let binUrl = URL(fileURLWithPath: overridePath)
            return (binUrl, binUrl.deletingLastPathComponent())
        }

        let sdkBase = URL(fileURLWithPath: "/usr/local/amoyfeels/sdk")
        guard let entries = try? fm.contentsOfDirectory(
            at: sdkBase,
            includingPropertiesForKeys: [.contentModificationDateKey],
            options: [.skipsHiddenFiles]
        ) else { return nil }

        let sorted = entries.sorted { a, b in
            let da = (try? a.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            let db = (try? b.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
            return da > db
        }

        for dir in sorted {
            let hubDir = dir.appendingPathComponent("hub")
            let bin = hubDir.appendingPathComponent("AmoyFeels.Editor.Panel")
            if fm.isExecutableFile(atPath: bin.path) {
                return (bin, hubDir)
            }
        }
        return nil
    }

    private func findFreePort(startingAt preferred: Int) -> Int {
        for candidate in [preferred, preferred + 1, preferred + 2, 0] {
            let fd = socket(AF_INET, SOCK_STREAM, 0)
            if fd < 0 { continue }
            defer { close(fd) }
            var addr = sockaddr_in()
            addr.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
            addr.sin_family = sa_family_t(AF_INET)
            addr.sin_port = in_port_t(candidate).bigEndian
            addr.sin_addr = in_addr(s_addr: INADDR_LOOPBACK.bigEndian)
            let bound = withUnsafePointer(to: &addr) {
                $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    Darwin.bind(fd, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
                }
            }
            if bound == 0 {
                if candidate != 0 { return candidate }
                var actual = sockaddr_in()
                var len = socklen_t(MemoryLayout<sockaddr_in>.size)
                _ = withUnsafeMutablePointer(to: &actual) {
                    $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                        getsockname(fd, $0, &len)
                    }
                }
                return Int(UInt16(bigEndian: actual.sin_port))
            }
        }
        return preferred
    }

    private func startHubServerAndLoad() {
        guard let (binUrl, hubDir) = findHubBinary() else {
            showError("AmoyFeels SDK Hub binary not found under /usr/local/amoyfeels/sdk/*/hub/. Reinstall AmoyFeelsSDK.")
            return
        }

        port = findFreePort(startingAt: 5177)
        let proc = Process()
        proc.executableURL = binUrl
        proc.currentDirectoryURL = hubDir
        proc.arguments = ["--port", "\(port)", "--token", token]

        // GUI apps launched by Finder/Spotlight inherit a minimal PATH — enrich it so
        // `dotnet run`, `dotnet publish`, `code`, and `python3` work seamlessly.
        var env = ProcessInfo.processInfo.environment
        let extraPath = "/usr/local/share/dotnet:/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin"
        env["PATH"] = extraPath + (env["PATH"].map { ":\($0)" } ?? "")
        proc.environment = env

        do {
            try proc.run()
            serverProcess = proc
        } catch {
            showError("Failed to start AmoyFeels Hub server: \(error.localizedDescription)")
            return
        }

        var targetComps = URLComponents()
        targetComps.scheme = "http"
        targetComps.host = "localhost"
        targetComps.port = port
        targetComps.path = "/"
        targetComps.queryItems = [URLQueryItem(name: "token", value: token)]
        let targetUrl = targetComps.url!

        var healthComps = URLComponents()
        healthComps.scheme = "http"
        healthComps.host = "localhost"
        healthComps.port = port
        healthComps.path = "/api/health"
        let healthUrl = healthComps.url!

        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            guard let self = self else { return }
            let deadline = Date().addingTimeInterval(10.0)
            var ready = false
            while Date() < deadline {
                var req = URLRequest(url: healthUrl, timeoutInterval: 0.5)
                req.setValue("Bearer \(self.token)", forHTTPHeaderField: "Authorization")
                let sem = DispatchSemaphore(value: 0)
                URLSession.shared.dataTask(with: req) { _, resp, _ in
                    if let http = resp as? HTTPURLResponse, http.statusCode == 200 {
                        ready = true
                    }
                    sem.signal()
                }.resume()
                sem.wait()
                if ready { break }
                Thread.sleep(forTimeInterval: 0.15)
            }
            DispatchQueue.main.async {
                if ready {
                    self.webView.load(URLRequest(url: targetUrl))
                } else {
                    self.showError("AmoyFeels Hub server did not respond on localhost:\(self.port). Ensure .NET 10 SDK is installed.")
                }
            }
        }
    }

    private func showError(_ msg: String) {
        let escaped = msg.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;")
        webView.loadHTMLString(
            """
            <!DOCTYPE html><html><body style="background:#0b1220;color:#eef2f7;font:-apple-system,sans-serif;display:grid;place-items:center;height:100vh;margin:0">
            <div style="background:#121c2e;border:1px solid #a33b2a;border-radius:12px;padding:28px 34px;max-width:520px">
            <h2 style="color:#f7c948;margin-top:0">◈ AmoyFeels Hub</h2>
            <p style="color:#f87171">\(escaped)</p>
            </div></body></html>
            """,
            baseURL: nil
        )
    }

    private func stopServer() {
        guard let p = serverProcess else { return }
        if p.isRunning { p.terminate() }
        serverProcess = nil
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.run()
