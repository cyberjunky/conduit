#if DEBUG
using Conduit.Core.OpenVpn;
using Conduit.Core.Storage;
using Microsoft.UI.Dispatching;

namespace Conduit.App.Services;

/// <summary>
/// Demo mode for the README screenshots (Debug builds only): <c>Conduit.exe --demo &lt;folder&gt;</c>. Made-up profiles,
/// history and a live-looking connection, all in that folder. It never starts openvpn and never touches the real
/// profiles, settings or history.
/// </summary>
public static class Demo
{
    public static string? Folder { get; private set; }
    private static DispatcherQueueTimer? _timer;

    /// <summary>Called first thing in Main: points every folder Conduit uses at the demo folder and fills it once.</summary>
    public static void Prepare(string folder)
    {
        Folder = Path.GetFullPath(folder);
        // English number and date formats, as in the rest of the README.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture;
        AppStorage.Directory = Path.Combine(Folder, "data");
        OpenVpnInstall.UserConfigDir = Path.Combine(Folder, "config");
        OpenVpnInstall.UserLogDir = Path.Combine(Folder, "log");
        if (Directory.Exists(OpenVpnInstall.UserConfigDir)) return;

        Directory.CreateDirectory(OpenVpnInstall.UserConfigDir);
        Directory.CreateDirectory(OpenVpnInstall.UserLogDir);
        foreach (var (name, host) in new[]
        {
            ("Acme office", "vpn.example.com"), ("Home lab", "home.example.org"),
            ("Frankfurt", "vpn-fra.example.net"), ("Amsterdam (TCP)", "vpn-ams.example.net"),
        })
            File.WriteAllText(Path.Combine(OpenVpnInstall.UserConfigDir, name + ".ovpn"),
                $"client\ndev tun\nproto udp\nremote {host} 1194\nnobind\npersist-key\npersist-tun\nverb 3\n");

        var history = TrafficHistory.Load();
        var rnd = new Random(42);
        var today = DateTime.Today;
        const long MB = 1024 * 1024;
        for (int d = 89; d >= 1; d--)
        {
            var day = today.AddDays(-d);
            bool weekday = day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
            if (weekday && rnd.NextDouble() < 0.85)
                Add(history, "Acme office", day.AddHours(8 + rnd.NextDouble()), TimeSpan.FromHours(7 + rnd.NextDouble() * 2),
                    (long)((500 + rnd.NextDouble() * 2000) * MB), (long)((120 + rnd.NextDouble() * 450) * MB));
            if (rnd.NextDouble() < (weekday ? 0.3 : 0.55))
                Add(history, "Home lab", day.AddHours(19 + rnd.NextDouble() * 2), TimeSpan.FromMinutes(30 + rnd.Next(150)),
                    (long)((80 + rnd.NextDouble() * 900) * MB), (long)((20 + rnd.NextDouble() * 200) * MB));
            if (rnd.NextDouble() < 0.08)
                Add(history, "Frankfurt", day.AddHours(13 + rnd.NextDouble() * 3), TimeSpan.FromMinutes(40 + rnd.Next(120)),
                    (long)((1500 + rnd.NextDouble() * 4000) * MB), (long)((60 + rnd.NextDouble() * 300) * MB));
            if (rnd.NextDouble() < 0.04)
                Add(history, "Amsterdam (TCP)", day.AddHours(10 + rnd.NextDouble() * 6), TimeSpan.FromMinutes(20 + rnd.Next(60)),
                    (long)((200 + rnd.NextDouble() * 600) * MB), (long)((30 + rnd.NextDouble() * 100) * MB));
        }
    }

    private static void Add(TrafficHistory history, string name, DateTime start, TimeSpan length, long bytesIn, long bytesOut)
    {
        string id = Path.Combine(OpenVpnInstall.UserConfigDir, name + ".ovpn").ToUpperInvariant();
        history.Add(new SessionRecord(id, name, start, start + length, bytesIn, bytesOut));
    }

    /// <summary>Shows Office connected (with a live chart) and Frankfurt connecting.</summary>
    public static void Start(ConnectionManager connections, DispatcherQueue dispatcher)
    {
        var now = DateTimeOffset.Now;
        var rnd = new Random(7);
        double phase = 0, burst = 0;
        RateSample Next(DateTimeOffset t)
        {
            phase += 0.11;
            // Now and then a download: it ramps up and fades over a few seconds, like real traffic.
            burst = rnd.NextDouble() < 0.025 ? 5 + rnd.NextDouble() * 5 : burst * 0.72;
            double down = (2.2 + 1.4 * Math.Sin(phase) + 0.8 * Math.Sin(phase * 2.7) + rnd.NextDouble() * 0.9 + burst) * 1024 * 1024;
            double up = (0.35 + 0.2 * Math.Sin(phase * 1.3 + 1) + rnd.NextDouble() * 0.25 + burst * 0.08) * 1024 * 1024;
            return new RateSample(t, Math.Max(0, down), Math.Max(0, up));
        }

        if (connections.Profiles.FirstOrDefault(p => p.Name == "Acme office") is { } office)
        {
            var samples = Enumerable.Range(0, VpnConnection.MaxSamples).Select(i => Next(now.AddSeconds(i - VpnConnection.MaxSamples))).ToList();
            var since = now.AddHours(-3).AddMinutes(-12).AddSeconds(-41);
            office.Connection.ShowDemo("CONNECTED", Log(since, "vpn.example.com", "203.0.113.10", "10.8.0.6", connected: true),
                since, "10.8.0.6", "203.0.113.10", "1194", samples, 2_183_000_000, 461_000_000);

            // Kept in a field: a timer that nothing refers to is collected and stops ticking.
            _timer = dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += (_, _) => { if (office.Connection.IsActive) office.Connection.AddDemoSample(Next(DateTimeOffset.Now)); };
            _timer.Start();
        }
        if (connections.Profiles.FirstOrDefault(p => p.Name == "Frankfurt") is { } frankfurt)
            frankfurt.Connection.ShowDemo("AUTH", Log(now.AddSeconds(-3), "vpn-fra.example.net", "198.51.100.24", null, connected: false));
        foreach (var p in connections.Profiles) p.Refresh();
    }

    private static IEnumerable<string> Log(DateTimeOffset start, string host, string ip, string? local, bool connected)
    {
        string T(int s) => start.AddSeconds(s).LocalDateTime.ToString("HH:mm:ss");
        yield return $"{T(0)}  OpenVPN 2.7.10 [git:v2.7.10/0e4f2a] Windows [SSL (OpenSSL)] [LZO] [LZ4] [PKCS11] [AEAD] [DCO]";
        yield return $"{T(0)}  Resolving address: {host}";
        yield return $"{T(0)}  TCP/UDP: Preserving recently used remote address: [AF_INET]{ip}:1194";
        yield return $"{T(1)}  UDPv4 link remote: [AF_INET]{ip}:1194";
        yield return $"{T(1)}  TLS: Initial packet from [AF_INET]{ip}:1194";
        yield return $"{T(1)}  VERIFY OK: depth=1, CN={host} CA";
        yield return $"{T(1)}  VERIFY OK: depth=0, CN={host}";
        yield return $"{T(2)}  Control Channel: TLSv1.3, cipher TLSv1.3 TLS_AES_256_GCM_SHA384, peer certificate: 384 bits ECsecp384r1";
        if (!connected) yield break;
        yield return $"{T(2)}  PUSH: Received control message: 'PUSH_REPLY,route-gateway 10.8.0.1,topology subnet,ping 10,ping-restart 60,ifconfig {local} 255.255.255.0,peer-id 0,cipher AES-256-GCM'";
        yield return $"{T(2)}  Data Channel: cipher 'AES-256-GCM', peer-id: 0";
        yield return $"{T(3)}  DCO device OpenVPN Data Channel Offload opened";
        yield return $"{T(3)}  IPv4 address set: {local}/24";
        yield return $"{T(3)}  Initialization Sequence Completed";
    }
}
#endif
