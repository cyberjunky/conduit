using System.Globalization;
using System.IO.Pipes;
using System.Text;

namespace Conduit.Core.OpenVpn;

public sealed class OpenVpnStartException(string message) : Exception(message);

/// <summary>
/// Starts openvpn.exe through the OpenVPN Interactive Service (\\.\pipe\openvpn\service).
/// The service runs openvpn.exe as the signed-in user and does the privileged network changes
/// (routes, DNS, adapter) on its behalf, so Conduit itself never needs administrator rights.
/// </summary>
/// <remarks>
/// Protocol (openvpnserv/interactive.c): the client writes one message, UTF-16, three NUL-terminated strings:
/// working directory, command-line options, and text for openvpn's stdin. The service answers
/// "0x00000000\n0x{pid}\nProcess ID" or "0x{error}\n{function}\n{message}". The pipe stays open; when openvpn
/// exits with an error the service writes one more error message, then disconnects.
/// </remarks>
public sealed class InteractiveService : IAsyncDisposable
{
    private const string PipeName = @"openvpn\service";
    private readonly NamedPipeClientStream _pipe;

    public int ProcessId { get; }

    private InteractiveService(NamedPipeClientStream pipe, int pid)
    {
        _pipe = pipe;
        ProcessId = pid;
    }

    public static async Task<InteractiveService> StartAsync(string workingDirectory, string options, string stdin, CancellationToken ct)
    {
        var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            try
            {
                await pipe.ConnectAsync(5000, ct);
            }
            catch (TimeoutException)
            {
                throw new OpenVpnStartException("The OpenVPN Interactive Service does not respond. Check that it is installed and running.");
            }
            pipe.ReadMode = PipeTransmissionMode.Message;

            byte[] request = Encoding.Unicode.GetBytes($"{workingDirectory}\0{options}\0{stdin}\0");
            await pipe.WriteAsync(request, ct);
            await pipe.FlushAsync(ct);

            string? reply = await ReadMessageAsync(pipe, ct)
                ?? throw new OpenVpnStartException("The OpenVPN Interactive Service closed the connection without an answer.");
            var (error, second, third) = ParseReply(reply);
            if (error != 0)
                throw new OpenVpnStartException(DescribeError(error, second, third));
            return new InteractiveService(pipe, (int)uint.Parse(second.AsSpan(2), NumberStyles.HexNumber));
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    /// <summary>Waits until openvpn ends. Returns the service's error message if it exited with an error, else null.</summary>
    public async Task<string?> WaitForExitAsync(CancellationToken ct)
    {
        try
        {
            string? message = await ReadMessageAsync(_pipe, ct);
            if (message is null) return null;
            var (_, second, third) = ParseReply(message);
            return string.IsNullOrWhiteSpace(third) ? second : $"{second.Trim()} {third.Trim()}".Trim();
        }
        catch (IOException) { return null; }
        catch (ObjectDisposedException) { return null; }
    }

    internal static (uint Error, string Second, string Third) ParseReply(string reply)
    {
        string[] parts = reply.Split('\n', 3);
        if (parts.Length < 2 || !parts[0].StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            || !uint.TryParse(parts[0].AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint error))
            throw new OpenVpnStartException($"Unexpected answer from the OpenVPN Interactive Service: {reply}");
        return (error, parts[1], parts.Length > 2 ? parts[2].TrimEnd('\0', '\r', '\n') : "");
    }

    private static string DescribeError(uint error, string function, string message)
    {
        // 0x20000000-0x20000003 are the service's own errors (interactive.c): the text is in the second line,
        // e.g. why the options or the config location were refused. Others are Windows errors: text in the third.
        if (error is >= 0x20000000 and <= 0x20000003) return function.Trim();
        string text = string.IsNullOrWhiteSpace(message) ? function : $"{message.Trim()} ({function.Trim()})";
        return $"OpenVPN could not be started: {text}";
    }

    private static async Task<string?> ReadMessageAsync(NamedPipeClientStream pipe, CancellationToken ct)
    {
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        do
        {
            int n = await pipe.ReadAsync(buffer, ct);
            if (n == 0) return message.Length == 0 ? null : Encoding.Unicode.GetString(message.ToArray());
            message.Write(buffer, 0, n);
        }
        while (!pipe.IsMessageComplete);
        return Encoding.Unicode.GetString(message.ToArray());
    }

    public ValueTask DisposeAsync() => _pipe.DisposeAsync();
}
