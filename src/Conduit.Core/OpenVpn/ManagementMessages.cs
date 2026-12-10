using System.Globalization;
using System.Text;

namespace Conduit.Core.OpenVpn;

/// <summary>One line from the OpenVPN management interface, parsed (see doc/management-notes.txt).</summary>
public abstract record MgmtMessage;

/// <summary>&gt;STATE:time,name,description,local_ip,remote_ip,remote_port,local_addr,local_port,local_ipv6</summary>
public sealed record StateMessage(DateTimeOffset Time, string Name, string Description, string LocalIp, string RemoteIp, string RemotePort, string LocalIpv6) : MgmtMessage;

/// <summary>&gt;BYTECOUNT:in,out (totals for this process since it started).</summary>
public sealed record ByteCountMessage(long BytesIn, long BytesOut) : MgmtMessage;

/// <summary>&gt;LOG:time,flags,text. Flags: I info, F fatal, N non-fatal, W warning, D debug.</summary>
public sealed record LogMessage(DateTimeOffset Time, string Flags, string Text) : MgmtMessage;

public sealed record HoldMessage(string Text) : MgmtMessage;

/// <summary>Static challenge from --static-challenge: SC:flag,text. Flag bit 0 = echo, bit 1 = concatenate with the password.</summary>
public sealed record StaticChallenge(bool Echo, bool Concatenate, string Text);

/// <summary>&gt;PASSWORD:Need 'type' username/password | password | username [UN:user64] [SC:flag,text]</summary>
public sealed record PasswordRequest(string Type, bool NeedsUsername, bool NeedsPassword, string? PreferredUsername, StaticChallenge? Challenge) : MgmtMessage;

/// <summary>Dynamic challenge from the server (CRV1:flags:state_id:user64:text), sent with an authentication failure.</summary>
public sealed record DynamicChallenge(bool Echo, bool ResponseRequired, string StateId, string Username, string Text);

/// <summary>&gt;PASSWORD:Verification Failed: 'type' ['CRV1:...']</summary>
public sealed record VerificationFailed(string Type, DynamicChallenge? Challenge) : MgmtMessage;

/// <summary>&gt;INFOMSG:WEB_AUTH:flags:url or OPEN_URL:url (single sign-on in the browser).</summary>
public sealed record WebAuthRequest(string Url) : MgmtMessage;

/// <summary>&gt;INFOMSG:CR_TEXT:flags:text, answered with cr-response (base64). Flag E = echo, R = response required.</summary>
public sealed record CrTextRequest(bool Echo, string Text) : MgmtMessage;

/// <summary>&gt;NEED-OK:Need 'type' confirmation MSG:text</summary>
public sealed record NeedOkRequest(string Type, string Text) : MgmtMessage;

public sealed record FatalMessage(string Text) : MgmtMessage;

/// <summary>SUCCESS: / ERROR: answer to a command.</summary>
public sealed record CommandResult(bool Success, string Text) : MgmtMessage;

/// <summary>Anything else (banner, END, notifications we do not act on).</summary>
public sealed record OtherMessage(string Line) : MgmtMessage;

public static class ManagementProtocol
{
    private const string PasswordPrompt = "ENTER PASSWORD:";

    public static MgmtMessage Parse(string line)
    {
        // The password prompt has no line end, so it is glued to the next line.
        while (line.StartsWith(PasswordPrompt, StringComparison.Ordinal)) line = line[PasswordPrompt.Length..];

        if (line.StartsWith("SUCCESS:", StringComparison.Ordinal)) return new CommandResult(true, line[8..].Trim());
        if (line.StartsWith("ERROR:", StringComparison.Ordinal)) return new CommandResult(false, line[6..].Trim());
        if (!line.StartsWith('>')) return new OtherMessage(line);

        int colon = line.IndexOf(':');
        if (colon < 0) return new OtherMessage(line);
        string kind = line[1..colon], body = line[(colon + 1)..];

        return kind switch
        {
            "STATE" => ParseState(body) ?? (MgmtMessage)new OtherMessage(line),
            "BYTECOUNT" => ParseByteCount(body) ?? (MgmtMessage)new OtherMessage(line),
            "LOG" => ParseLog(body),
            "HOLD" => new HoldMessage(body),
            "PASSWORD" => ParsePassword(body) ?? new OtherMessage(line),
            "INFOMSG" => ParseInfo(body) ?? new OtherMessage(line),
            "NEED-OK" => ParseNeedOk(body) ?? (MgmtMessage)new OtherMessage(line),
            "FATAL" => new FatalMessage(body),
            _ => new OtherMessage(line),
        };
    }

    private static StateMessage? ParseState(string body)
    {
        string[] f = body.Split(',');
        if (f.Length < 2 || !long.TryParse(f[0], out long t)) return null;
        string At(int i) => i < f.Length ? f[i] : "";
        return new StateMessage(DateTimeOffset.FromUnixTimeSeconds(t), f[1], At(2), At(3), At(4), At(5), At(8));
    }

    private static ByteCountMessage? ParseByteCount(string body)
    {
        string[] f = body.Split(',');
        return f.Length >= 2 && long.TryParse(f[0], out long i) && long.TryParse(f[1], out long o) ? new ByteCountMessage(i, o) : null;
    }

    private static LogMessage ParseLog(string body)
    {
        string[] f = body.Split(',', 3);
        if (f.Length < 3 || !long.TryParse(f[0], out long t)) return new LogMessage(DateTimeOffset.Now, "", body);
        return new LogMessage(DateTimeOffset.FromUnixTimeSeconds(t), f[1], f[2]);
    }

    private static MgmtMessage? ParsePassword(string body)
    {
        if (body.StartsWith("Need '", StringComparison.Ordinal))
        {
            int end = body.IndexOf('\'', 6);
            if (end < 0) return null;
            string type = body[6..end];
            string rest = body[(end + 1)..].Trim();

            bool user = rest.StartsWith("username", StringComparison.Ordinal);
            bool pass = rest.StartsWith("password", StringComparison.Ordinal) || rest.StartsWith("username/password", StringComparison.Ordinal);

            string? preferred = null;
            int un = rest.IndexOf(" UN:", StringComparison.Ordinal);
            if (un >= 0)
            {
                int stop = rest.IndexOf(' ', un + 4);
                preferred = FromBase64(stop < 0 ? rest[(un + 4)..] : rest[(un + 4)..stop]);
            }

            StaticChallenge? sc = null;
            int scAt = rest.IndexOf(" SC:", StringComparison.Ordinal);
            if (scAt >= 0)
            {
                string s = rest[(scAt + 4)..];
                int comma = s.IndexOf(',');
                if (comma > 0 && int.TryParse(s[..comma], out int flag))
                    sc = new StaticChallenge((flag & 1) != 0, (flag & 2) != 0, s[(comma + 1)..]);
            }
            return new PasswordRequest(type, user, pass, preferred, sc);
        }

        if (body.StartsWith("Verification Failed: '", StringComparison.Ordinal))
        {
            const int start = 22;
            int end = body.IndexOf('\'', start);
            if (end < 0) return null;
            string type = body[start..end];
            DynamicChallenge? dc = null;
            int crv = body.IndexOf("['CRV1:", end, StringComparison.Ordinal);
            if (crv >= 0)
            {
                string s = body[(crv + 7)..];
                if (s.EndsWith("']", StringComparison.Ordinal)) s = s[..^2];
                string[] f = s.Split(':', 4);
                if (f.Length == 4)
                {
                    var flags = f[0].Split(',');
                    dc = new DynamicChallenge(flags.Contains("E"), flags.Contains("R"), f[1], FromBase64(f[2]) ?? "", f[3]);
                }
            }
            return new VerificationFailed(type, dc);
        }
        return null;
    }

    private static MgmtMessage? ParseInfo(string body)
    {
        if (body.StartsWith("WEB_AUTH:", StringComparison.Ordinal) || body.StartsWith("OPEN_URL:", StringComparison.Ordinal))
        {
            // WEB_AUTH:flags:url - the flags may hold a proxy description, so find the URL itself.
            int http = body.IndexOf("https://", StringComparison.OrdinalIgnoreCase);
            if (http < 0) http = body.IndexOf("http://", StringComparison.OrdinalIgnoreCase);
            return http < 0 ? null : new WebAuthRequest(body[http..].Trim());
        }
        if (body.StartsWith("CR_TEXT:", StringComparison.Ordinal))
        {
            string[] f = body[8..].Split(':', 2);
            if (f.Length < 2) return null;
            return new CrTextRequest(f[0].Split(',').Contains("E"), f[1]);
        }
        return null;
    }

    private static NeedOkRequest? ParseNeedOk(string body)
    {
        if (!body.StartsWith("Need '", StringComparison.Ordinal)) return null;
        int end = body.IndexOf('\'', 6);
        if (end < 0) return null;
        int msg = body.IndexOf("MSG:", end, StringComparison.Ordinal);
        return new NeedOkRequest(body[6..end], msg < 0 ? "" : body[(msg + 4)..]);
    }

    private static string? FromBase64(string s)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
        catch (FormatException) { return null; }
    }

    public static string ToBase64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    /// <summary>Quotes a value for a management command (same escaping as the config file).</summary>
    public static string Quote(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>
    /// The command lines that send a username or password. Commands are limited to 256 bytes, so a long password
    /// uses the multi-line base64 form (management version 5 and up): the command, base64 lines, END.
    /// </summary>
    public static IReadOnlyList<string> CredentialCommand(string what, string type, string value)
    {
        string single = $"{what} {Quote(type)} {Quote(value)}";
        if (Encoding.UTF8.GetByteCount(single) < 250 || what != "password") return [single];
        var lines = new List<string> { $"{what} {Quote(type)}" };
        string b64 = ToBase64(value);
        for (int i = 0; i < b64.Length; i += 1000) lines.Add(b64.Substring(i, Math.Min(1000, b64.Length - i)));
        lines.Add("END");
        return lines;
    }

    /// <summary>The password to send with a static challenge response.</summary>
    public static string StaticChallengePassword(StaticChallenge sc, string password, string response) =>
        sc.Concatenate ? password + response : $"SCRV1:{ToBase64(password)}:{ToBase64(response)}";

    /// <summary>The password to send with a dynamic (CRV1) challenge response.</summary>
    public static string DynamicChallengePassword(DynamicChallenge dc, string response) => $"CRV1::{dc.StateId}::{response}";
}
