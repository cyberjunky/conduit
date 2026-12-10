using System.Diagnostics;
using Conduit.Core.Storage;

namespace Conduit.Core.OpenVpn;

public enum ConnectionStatus { Disconnected, Connecting, Connected, Reconnecting, Disconnecting }

public enum PromptKind { UserPass, Username, Passphrase, Challenge }

/// <summary>What to ask the user. <see cref="Error"/> is set when an earlier answer was refused.</summary>
public sealed record CredentialRequest(
    Profile Profile, PromptKind Kind, string Title, string? Username, string? ChallengeText, bool ChallengeEcho,
    bool NeedsChallenge, bool CanSave, string? Error);

public sealed record CredentialAnswer(string Username, string Password, string Response, bool Save);

/// <summary>What a connection needs from the user interface.</summary>
public interface IConnectionUi
{
    /// <summary>Returns null when the user cancels: the connection is then closed.</summary>
    Task<CredentialAnswer?> AskAsync(CredentialRequest request, CancellationToken ct);
    Task<bool> ConfirmAsync(Profile profile, string title, string text, CancellationToken ct);
    void OpenUrl(Uri url);
}

/// <summary>One sample of the throughput, in bytes per second.</summary>
public readonly record struct RateSample(DateTimeOffset Time, double InPerSecond, double OutPerSecond);

/// <summary>
/// One profile's connection: starts openvpn through the Interactive Service, drives it over the management
/// interface, answers its questions through <see cref="IConnectionUi"/>, and keeps the live statistics.
/// Not thread-safe by design: create and use it on the UI thread; its awaits resume there.
/// </summary>
public sealed class VpnConnection(Profile profile, OpenVpnInstall install, IConnectionUi ui, TrafficHistory history)
{
    public const int MaxLogLines = 2000;
    public const int MaxSamples = 300;

    private OpenVpnInstall _install = install;
    private ManagementClient? _mgmt;
    private InteractiveService? _service;
    private CancellationTokenSource? _cts;
    private bool _userStopped;
    private long _lastIn = -1, _lastOut = -1;
    private DateTimeOffset _lastSampleTime;
    private DynamicChallenge? _pendingChallenge;
    private bool _usedSavedAuth, _usedSavedKey, _authFailed, _keyFailed;
    private readonly List<string> _log = [];
    private readonly Queue<RateSample> _samples = new();

    public Profile Profile { get; private set; } = profile;
    public ConnectionStatus Status { get; private set; }
    /// <summary>OpenVPN's own state name (RESOLVE, AUTH, GET_CONFIG, …) while connecting.</summary>
    public string Detail { get; private set; } = "";
    public string? LastError { get; private set; }
    public string LocalIp { get; private set; } = "";
    public string LocalIpv6 { get; private set; } = "";
    public string RemoteIp { get; private set; } = "";
    public string RemotePort { get; private set; } = "";
    public DateTimeOffset? ConnectedSince { get; private set; }
    public DateTimeOffset? SessionStart { get; private set; }
    public long SessionIn { get; private set; }
    public long SessionOut { get; private set; }
    public double PeakIn { get; private set; }
    public double PeakOut { get; private set; }
    public IReadOnlyList<string> Log => _log;
    public IReadOnlyCollection<RateSample> Samples => _samples;
    public RateSample? Current => _samples.Count > 0 ? _samples.Last() : null;
    public bool IsActive => Status != ConnectionStatus.Disconnected;

    public event Action<VpnConnection>? Changed;
    public event Action<VpnConnection>? StatsUpdated;
    public event Action<VpnConnection, string>? LogAdded;
    /// <summary>Raised when a connection ends: the error, or null when it was closed normally.</summary>
    public event Action<VpnConnection, string?>? Ended;

    /// <summary>A rescan found the profile renamed or moved, or OpenVPN (re)installed; keep the running connection.</summary>
    public void Update(Profile p, OpenVpnInstall i)
    {
        Profile = p;
        _install = i;
    }

    public async Task ConnectAsync()
    {
        if (IsActive) return;
        Reset();
        Status = ConnectionStatus.Connecting;
        Detail = "Starting";
        Changed?.Invoke(this);

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        try
        {
            if (!_install.IsInstalled) throw new OpenVpnStartException("OpenVPN is not installed.");
            Directory.CreateDirectory(OpenVpnInstall.UserLogDir);

            int port = ManagementClient.FindFreePort();
            string password = ManagementClient.NewPassword();
            string version = typeof(VpnConnection).Assembly.GetName().Version?.ToString(3) ?? "1.0";
            string options = string.Join(' ',
                $"--config \"{Profile.ConfigPath}\"",
                $"--log \"{Profile.LogPath}\"",
                $"--management 127.0.0.1 {port} stdin",
                "--management-query-passwords --management-hold --auth-retry interact",
                $"--setenv IV_GUI_VER \"Conduit {version}\"",
                "--setenv IV_SSO openurl,webauth,crtext");

            _service = await InteractiveService.StartAsync(Profile.Directory, options, password + "\n", ct);
            var exited = _service.WaitForExitAsync(ct);

            using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connectTimeout.CancelAfter(TimeSpan.FromSeconds(15));
                var connect = ManagementClient.ConnectAsync(port, password, connectTimeout.Token);
                if (await Task.WhenAny(connect, exited) == exited)
                {
                    await connectTimeout.CancelAsync();
                    throw new OpenVpnStartException(await exited ?? "OpenVPN stopped right after it started. See the log file for details.");
                }
                _mgmt = await connect;
            }

            await _mgmt.SendAsync("version 6", "state on", "log on", "bytecount 1");   // >HOLD follows: released there
            AddLog($"Started openvpn (process {_service.ProcessId})");

            await foreach (var message in _mgmt.ReadAllAsync(ct))
                await HandleAsync(message, ct);

            string? exitError = await WaitBriefly(exited);
            Finish(_userStopped ? null : exitError ?? LastError);
        }
        catch (OperationCanceledException) when (_userStopped)
        {
            KillProcess();   // stopped before the management connection: openvpn would wait on hold forever
            Finish(null);
        }
        catch (Exception ex)   // whatever went wrong, the connection must end in a clean state
        {
            KillProcess();
            Finish(ex is OperationCanceledException ? "OpenVPN did not open its management interface in time." : ex.Message);
        }
    }

    public async Task DisconnectAsync()
    {
        if (!IsActive || Status == ConnectionStatus.Disconnecting) return;
        _userStopped = true;
        Status = ConnectionStatus.Disconnecting;
        Changed?.Invoke(this);

        if (_mgmt is null)
        {
            if (_cts is null) Finish(null);   // nothing was started (demo mode)
            else _cts.Cancel();
            return;
        }
        var service = _service;
        try { await _mgmt.SendAsync("signal SIGTERM"); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }

        // openvpn normally exits within a second or two; if it hangs, end it (the service then undoes its changes).
        for (int i = 0; i < 50 && IsActive && _service == service; i++) await Task.Delay(200);
        if (IsActive && _service == service)
        {
            KillProcess();
            _cts?.Cancel();
        }
    }

    /// <summary>The service gives the user PROCESS_TERMINATE on the openvpn process it started.</summary>
    private void KillProcess()
    {
        if (_service is not { } s) return;
        try
        {
            using var p = Process.GetProcessById(s.ProcessId);
            if (p.ProcessName.Equals("openvpn", StringComparison.OrdinalIgnoreCase)) p.Kill();
        }
        catch (Exception) { }
    }

    /// <summary>Asks openvpn to reconnect (SIGHUP re-reads the config and connects again).</summary>
    public async Task ReconnectAsync()
    {
        if (_mgmt is null || Status is ConnectionStatus.Disconnecting or ConnectionStatus.Disconnected) return;
        try { await _mgmt.SendAsync("signal SIGHUP"); }
        catch (IOException) { }
    }

    private async Task HandleAsync(MgmtMessage message, CancellationToken ct)
    {
        switch (message)
        {
            case StateMessage s:
                OnState(s);
                break;
            case ByteCountMessage b:
                OnByteCount(b);
                break;
            case LogMessage l:
                AddLog($"{l.Time.LocalDateTime:HH:mm:ss}  {l.Text}");
                break;
            case HoldMessage:
                await _mgmt!.SendAsync("hold release");
                break;
            case PasswordRequest p:
                await OnPasswordRequestAsync(p, ct);
                break;
            case VerificationFailed v:
                OnVerificationFailed(v);
                break;
            case WebAuthRequest w:
                if (Uri.TryCreate(w.Url, UriKind.Absolute, out var url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
                {
                    AddLog("Opening the sign-in page in your browser");
                    ui.OpenUrl(url);
                }
                break;
            case CrTextRequest cr:
                await OnCrTextAsync(cr, ct);
                break;
            case NeedOkRequest n:
                bool ok = await ui.ConfirmAsync(Profile, n.Type, n.Text, ct);
                await _mgmt!.SendAsync($"needok {n.Type} {(ok ? "ok" : "cancel")}");
                break;
            case FatalMessage f:
                LastError = f.Text;
                AddLog("Fatal: " + f.Text);
                break;
            case CommandResult { Success: false } e:
                AddLog("Management: " + e.Text);
                break;
        }
    }

    private void OnState(StateMessage s)
    {
        Detail = s.Name;
        switch (s.Name)
        {
            case "CONNECTED":
                Status = ConnectionStatus.Connected;
                LocalIp = s.LocalIp;
                LocalIpv6 = s.LocalIpv6;
                RemoteIp = s.RemoteIp;
                RemotePort = s.RemotePort;
                ConnectedSince = DateTimeOffset.Now;
                SessionStart ??= ConnectedSince;
                LastError = null;
                _authFailed = _keyFailed = false;
                break;
            case "RECONNECTING":
                if (Status != ConnectionStatus.Disconnecting) Status = ConnectionStatus.Reconnecting;
                ConnectedSince = null;
                break;
            case "EXITING":
                if (Status != ConnectionStatus.Disconnecting) Status = ConnectionStatus.Disconnecting;
                break;
            default:
                if (Status is ConnectionStatus.Connected) Status = ConnectionStatus.Reconnecting;
                break;
        }
        Changed?.Invoke(this);
    }

    private void OnByteCount(ByteCountMessage b)
    {
        var now = DateTimeOffset.Now;
        if (_lastIn < 0 || b.BytesIn < _lastIn || b.BytesOut < _lastOut)
        {
            // First count, or openvpn restarted its counters: just take the new base.
            _lastIn = b.BytesIn;
            _lastOut = b.BytesOut;
            _lastSampleTime = now;
            return;
        }
        long dIn = b.BytesIn - _lastIn, dOut = b.BytesOut - _lastOut;
        double seconds = Math.Max(0.25, (now - _lastSampleTime).TotalSeconds);
        _lastIn = b.BytesIn;
        _lastOut = b.BytesOut;
        _lastSampleTime = now;
        if (SessionStart is not null)
        {
            SessionIn += dIn;
            SessionOut += dOut;
        }
        var sample = new RateSample(now, dIn / seconds, dOut / seconds);
        PeakIn = Math.Max(PeakIn, sample.InPerSecond);
        PeakOut = Math.Max(PeakOut, sample.OutPerSecond);
        _samples.Enqueue(sample);
        while (_samples.Count > MaxSamples) _samples.Dequeue();
        StatsUpdated?.Invoke(this);
    }

    private async Task OnPasswordRequestAsync(PasswordRequest p, CancellationToken ct)
    {
        bool isKey = p.Type == "Private Key";
        string target = CredentialStore.Target(Profile.Id, Profile.Name, isKey ? "key" : p.Type == "Auth" ? "auth" : "proxy");
        var mgmt = _mgmt!;

        // The server sent a dynamic challenge with the last failure: answer it (the username comes from the challenge).
        if (!isKey && _pendingChallenge is { } dc && p.Type == "Auth")
        {
            _pendingChallenge = null;
            var answer = await ui.AskAsync(new CredentialRequest(Profile, PromptKind.Challenge, "Verification required", dc.Username,
                dc.Text, dc.Echo, true, false, null), ct);
            if (answer is null) { await CancelAsync(); return; }
            await mgmt.SendCommandAsync(ManagementProtocol.CredentialCommand("username", p.Type, dc.Username));
            await mgmt.SendCommandAsync(ManagementProtocol.CredentialCommand("password", p.Type, ManagementProtocol.DynamicChallengePassword(dc, answer.Response)));
            return;
        }

        var saved = CredentialStore.Read(target);
        bool savedFailed = isKey ? _keyFailed : _authFailed;

        if (isKey)
        {
            if (saved is { } k && !savedFailed)
            {
                _usedSavedKey = true;
                await mgmt.SendCommandAsync(ManagementProtocol.CredentialCommand("password", p.Type, k.Secret));
                return;
            }
            var answer = await ui.AskAsync(new CredentialRequest(Profile, PromptKind.Passphrase, "Private key passphrase", null, null, false, false, true,
                savedFailed ? "The passphrase was not accepted." : null), ct);
            if (answer is null) { await CancelAsync(); return; }
            _usedSavedKey = false;
            if (answer.Save) CredentialStore.Write(target, "", answer.Password);
            await mgmt.SendCommandAsync(ManagementProtocol.CredentialCommand("password", p.Type, answer.Password));
            return;
        }

        if (p.NeedsUsername && !p.NeedsPassword)
        {
            var answer = await ui.AskAsync(new CredentialRequest(Profile, PromptKind.Username, "Sign in", saved?.UserName ?? p.PreferredUsername,
                null, false, false, false, null), ct);
            if (answer is null) { await CancelAsync(); return; }
            await mgmt.SendCommandAsync(ManagementProtocol.CredentialCommand("username", p.Type, answer.Username));
            return;
        }

        // Username and password, possibly with a static challenge (a one-time code that is never saved).
        string title = p.Type == "Auth" ? "Sign in" : $"{p.Type} sign-in";
        CredentialAnswer? a;
        if (saved is { } s && !savedFailed && (p.Challenge is null || !string.IsNullOrEmpty(s.Secret)))
        {
            _usedSavedAuth = true;
            if (p.Challenge is { } challenge)
            {
                var code = await ui.AskAsync(new CredentialRequest(Profile, PromptKind.Challenge, "Verification required", s.UserName,
                    challenge.Text, challenge.Echo, true, false, null), ct);
                if (code is null) { await CancelAsync(); return; }
                a = new CredentialAnswer(s.UserName, s.Secret, code.Response, false);
            }
            else a = new CredentialAnswer(s.UserName, s.Secret, "", false);
        }
        else
        {
            _usedSavedAuth = false;
            a = await ui.AskAsync(new CredentialRequest(Profile, PromptKind.UserPass, title, saved?.UserName ?? p.PreferredUsername,
                p.Challenge?.Text, p.Challenge?.Echo ?? false, p.Challenge is not null, true,
                savedFailed ? "The username or password was not accepted." : null), ct);
            if (a is null) { await CancelAsync(); return; }
            if (a.Save) CredentialStore.Write(target, a.Username, a.Password);
        }

        string password = p.Challenge is { } sc ? ManagementProtocol.StaticChallengePassword(sc, a.Password, a.Response) : a.Password;
        await mgmt.SendCommandAsync(ManagementProtocol.CredentialCommand("username", p.Type, a.Username));
        await mgmt.SendCommandAsync(ManagementProtocol.CredentialCommand("password", p.Type, password));
    }

    private void OnVerificationFailed(VerificationFailed v)
    {
        if (v.Challenge is { } dc)
        {
            _pendingChallenge = dc;   // openvpn restarts and asks again; answer with the challenge response then
            return;
        }
        if (v.Type == "Private Key")
        {
            _keyFailed = true;
            if (_usedSavedKey) CredentialStore.Delete(CredentialStore.Target(Profile.Id, Profile.Name, "key"));
        }
        else
        {
            _authFailed = true;
            AddLog("Authentication failed");
            // A saved password that no longer works is removed, so it is asked for (and can be saved) again.
            if (_usedSavedAuth) CredentialStore.Delete(CredentialStore.Target(Profile.Id, Profile.Name, v.Type == "Auth" ? "auth" : "proxy"));
        }
    }

    private async Task OnCrTextAsync(CrTextRequest cr, CancellationToken ct)
    {
        var answer = await ui.AskAsync(new CredentialRequest(Profile, PromptKind.Challenge, "Verification required", null, cr.Text, cr.Echo, true, false, null), ct);
        if (answer is null) { await CancelAsync(); return; }
        await _mgmt!.SendAsync("cr-response " + ManagementProtocol.ToBase64(answer.Response));
    }

    private async Task CancelAsync()
    {
        AddLog("Cancelled by the user");
        await DisconnectAsync();
    }

    private static async Task<string?> WaitBriefly(Task<string?> exited)
    {
        var done = await Task.WhenAny(exited, Task.Delay(3000));
        return done == exited ? await exited : null;
    }

#if DEBUG
    /// <summary>
    /// Demo mode (screenshots, Debug builds only): shows a made-up state without starting anything. Connected when
    /// <paramref name="since"/> is given, otherwise connecting (<paramref name="detail"/> is OpenVPN's state name).
    /// </summary>
    public void ShowDemo(string detail, IEnumerable<string> log, DateTimeOffset? since = null, string localIp = "",
        string remoteIp = "", string remotePort = "", IEnumerable<RateSample>? samples = null, long sessionIn = 0, long sessionOut = 0)
    {
        Reset();
        foreach (string line in log) AddLog(line);
        Status = since is null ? ConnectionStatus.Connecting : ConnectionStatus.Connected;
        Detail = detail;
        ConnectedSince = SessionStart = since;
        LocalIp = localIp;
        RemoteIp = remoteIp;
        RemotePort = remotePort;
        SessionIn = sessionIn;
        SessionOut = sessionOut;
        foreach (var s in samples ?? []) AddDemoSample(s, count: false);
        Changed?.Invoke(this);
        StatsUpdated?.Invoke(this);
    }

    /// <summary>Demo mode: one more second of made-up traffic.</summary>
    public void AddDemoSample(RateSample s, bool count = true)
    {
        if (count)
        {
            SessionIn += (long)s.InPerSecond;
            SessionOut += (long)s.OutPerSecond;
        }
        PeakIn = Math.Max(PeakIn, s.InPerSecond);
        PeakOut = Math.Max(PeakOut, s.OutPerSecond);
        _samples.Enqueue(s);
        while (_samples.Count > MaxSamples) _samples.Dequeue();
        if (count) StatsUpdated?.Invoke(this);
    }
#endif

    private void AddLog(string line)
    {
        _log.Add(line);
        if (_log.Count > MaxLogLines) _log.RemoveRange(0, _log.Count - MaxLogLines);
        LogAdded?.Invoke(this, line);
    }

    private void Reset()
    {
        _userStopped = false;
        _lastIn = _lastOut = -1;
        _pendingChallenge = null;
        _usedSavedAuth = _usedSavedKey = _authFailed = _keyFailed = false;
        _log.Clear();
        _samples.Clear();
        LastError = null;
        LocalIp = LocalIpv6 = RemoteIp = RemotePort = "";
        ConnectedSince = SessionStart = null;
        SessionIn = SessionOut = 0;
        PeakIn = PeakOut = 0;
    }

    private void Finish(string? error)
    {
        if (SessionStart is { } start)
            history.Add(new SessionRecord(Profile.Id, Profile.Name, start, DateTimeOffset.Now, SessionIn, SessionOut));

        if (_mgmt is not null) _ = _mgmt.DisposeAsync().AsTask();
        if (_service is not null) _ = _service.DisposeAsync().AsTask();
        _mgmt = null;
        _service = null;
        _cts?.Dispose();
        _cts = null;

        LastError = error;
        if (error is not null) AddLog("Error: " + error);
        else AddLog("Disconnected");
        Status = ConnectionStatus.Disconnected;
        Detail = "";
        ConnectedSince = null;
        SessionStart = null;
        Changed?.Invoke(this);
        Ended?.Invoke(this, error);
    }
}
