using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Conduit.Core.OpenVpn;

/// <summary>
/// The TCP connection to openvpn's management interface. It listens on 127.0.0.1 only, on a port chosen per
/// connection, and asks for a random password that openvpn read from its stdin, so no other program can use it.
/// </summary>
/// <remarks>
/// One command at a time: the next is written only after openvpn answered the previous one (SUCCESS/ERROR).
/// openvpn drops a command that arrives while it is still handling one inside a password query, so sending
/// "username" and "password" back to back loses the password.
/// </remarks>
public sealed class ManagementClient : IAsyncDisposable
{
    private readonly TcpClient _tcp;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Queue<IReadOnlyList<string>> _pending = new();
    private readonly Lock _gate = new();
    private bool _awaitingAnswer;

    private ManagementClient(TcpClient tcp)
    {
        _tcp = tcp;
        var stream = tcp.GetStream();
        var utf8 = new UTF8Encoding(false);
        _reader = new StreamReader(stream, utf8);
        _writer = new StreamWriter(stream, utf8) { NewLine = "\n", AutoFlush = true };
    }

    /// <summary>A port that is free now. openvpn binds it a moment later; a clash fails the start, which then reports it.</summary>
    public static int FindFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public static string NewPassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>Connects as soon as openvpn listens, and sends the password. Gives up when <paramref name="ct"/> fires.</summary>
    public static async Task<ManagementClient> ConnectAsync(int port, string password, CancellationToken ct)
    {
        while (true)
        {
            var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            try
            {
                await tcp.ConnectAsync(IPAddress.Loopback, port, ct);
                var client = new ManagementClient(tcp);
                await client.SendAsync(password);   // answered with "SUCCESS: password is correct"
                return client;
            }
            catch (SocketException)
            {
                tcp.Dispose();
                await Task.Delay(150, ct);
            }
        }
    }

    /// <summary>Queues single-line commands, each sent once the one before it was answered.</summary>
    public async Task SendAsync(params string[] commands)
    {
        foreach (string c in commands) await SendCommandAsync([c]);
    }

    /// <summary>Queues one command, which may span several lines (the multi-line password form).</summary>
    public async Task SendCommandAsync(IReadOnlyList<string> lines)
    {
        lock (_gate)
        {
            if (_awaitingAnswer)
            {
                _pending.Enqueue(lines);
                return;
            }
            _awaitingAnswer = true;
        }
        await WriteAsync(lines);
    }

    private async Task WriteAsync(IReadOnlyList<string> lines)
    {
        await _writeLock.WaitAsync();
        try
        {
            foreach (string line in lines) await _writer.WriteLineAsync(line);
        }
        finally { _writeLock.Release(); }
    }

    private async Task OnAnsweredAsync()
    {
        IReadOnlyList<string>? next;
        lock (_gate)
        {
            if (!_pending.TryDequeue(out next))
            {
                _awaitingAnswer = false;
                return;
            }
        }
        await WriteAsync(next);
    }

    /// <summary>Messages until openvpn closes the connection.</summary>
    public async IAsyncEnumerable<MgmtMessage> ReadAllAsync([EnumeratorCancellation] CancellationToken ct)
    {
        while (true)
        {
            string? line;
            try { line = await _reader.ReadLineAsync(ct); }
            catch (IOException) { yield break; }
            catch (ObjectDisposedException) { yield break; }
            if (line is null) yield break;
            if (line.Length == 0) continue;

            var message = ManagementProtocol.Parse(line);
            if (message is CommandResult)
            {
                try { await OnAnsweredAsync(); }
                catch (IOException) { yield break; }
            }
            yield return message;
        }
    }

    public ValueTask DisposeAsync()
    {
        _tcp.Dispose();
        _writeLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
