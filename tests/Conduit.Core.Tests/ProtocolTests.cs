using Conduit.Core.OpenVpn;
using Conduit.Core.Storage;

namespace Conduit.Core.Tests;

[TestClass]
public sealed class ProtocolTests
{
    [TestMethod]
    public void State_Connected_IsParsed()
    {
        var m = (StateMessage)ManagementProtocol.Parse(">STATE:1700000000,CONNECTED,SUCCESS,10.8.0.6,203.0.113.5,1194,,,fd00::6");
        Assert.AreEqual("CONNECTED", m.Name);
        Assert.AreEqual("10.8.0.6", m.LocalIp);
        Assert.AreEqual("203.0.113.5", m.RemoteIp);
        Assert.AreEqual("1194", m.RemotePort);
        Assert.AreEqual("fd00::6", m.LocalIpv6);
        Assert.AreEqual(DateTimeOffset.FromUnixTimeSeconds(1700000000), m.Time);
    }

    [TestMethod]
    public void PasswordPrompt_GluedToNextLine_IsStripped()
    {
        var m = (CommandResult)ManagementProtocol.Parse("ENTER PASSWORD:SUCCESS: password is correct");
        Assert.IsTrue(m.Success);
    }

    [TestMethod]
    public void ByteCount_And_Log_AreParsed()
    {
        var b = (ByteCountMessage)ManagementProtocol.Parse(">BYTECOUNT:12345,678");
        Assert.AreEqual(12345, b.BytesIn);
        Assert.AreEqual(678, b.BytesOut);
        var l = (LogMessage)ManagementProtocol.Parse(">LOG:1700000000,I,Peer Connection Initiated with [AF_INET]1.2.3.4:1194, more");
        Assert.AreEqual("I", l.Flags);
        Assert.AreEqual("Peer Connection Initiated with [AF_INET]1.2.3.4:1194, more", l.Text);
    }

    [TestMethod]
    public void PasswordRequests_AreParsed()
    {
        var up = (PasswordRequest)ManagementProtocol.Parse(">PASSWORD:Need 'Auth' username/password");
        Assert.AreEqual("Auth", up.Type);
        Assert.IsTrue(up.NeedsUsername && up.NeedsPassword);
        Assert.IsNull(up.Challenge);

        var key = (PasswordRequest)ManagementProtocol.Parse(">PASSWORD:Need 'Private Key' password");
        Assert.AreEqual("Private Key", key.Type);
        Assert.IsTrue(key.NeedsPassword && !key.NeedsUsername);

        var user = (PasswordRequest)ManagementProtocol.Parse(">PASSWORD:Need 'Auth' username");
        Assert.IsTrue(user.NeedsUsername && !user.NeedsPassword);

        var sc = (PasswordRequest)ManagementProtocol.Parse(">PASSWORD:Need 'Auth' username/password UN:Ym9i SC:1,Please enter token PIN");
        Assert.AreEqual("bob", sc.PreferredUsername);
        Assert.IsNotNull(sc.Challenge);
        Assert.IsTrue(sc.Challenge.Echo);
        Assert.IsFalse(sc.Challenge.Concatenate);
        Assert.AreEqual("Please enter token PIN", sc.Challenge.Text);
    }

    [TestMethod]
    public void DynamicChallenge_IsParsed()
    {
        var v = (VerificationFailed)ManagementProtocol.Parse(">PASSWORD:Verification Failed: 'Auth' ['CRV1:R,E:Om01u7Fh4LrGBS7uh0SWmzwabUiGiW6l:Y3Ix:Please enter token PIN']");
        Assert.AreEqual("Auth", v.Type);
        Assert.IsNotNull(v.Challenge);
        Assert.AreEqual("Om01u7Fh4LrGBS7uh0SWmzwabUiGiW6l", v.Challenge.StateId);
        Assert.AreEqual("cr1", v.Challenge.Username);
        Assert.IsTrue(v.Challenge.Echo && v.Challenge.ResponseRequired);
        Assert.AreEqual("Please enter token PIN", v.Challenge.Text);
        Assert.AreEqual("CRV1::Om01u7Fh4LrGBS7uh0SWmzwabUiGiW6l::8675309", ManagementProtocol.DynamicChallengePassword(v.Challenge, "8675309"));

        var plain = (VerificationFailed)ManagementProtocol.Parse(">PASSWORD:Verification Failed: 'Auth'");
        Assert.IsNull(plain.Challenge);
    }

    [TestMethod]
    public void StaticChallenge_EncodesAsDocumented()
    {
        // management-notes.txt: SCRV1:YmFy:ODY3NTMwOQ== for password "bar" and response "8675309".
        Assert.AreEqual("SCRV1:YmFy:ODY3NTMwOQ==", ManagementProtocol.StaticChallengePassword(new StaticChallenge(true, false, ""), "bar", "8675309"));
        Assert.AreEqual("bar8675309", ManagementProtocol.StaticChallengePassword(new StaticChallenge(true, true, ""), "bar", "8675309"));
    }

    [TestMethod]
    public void WebAuth_And_CrText_AreParsed()
    {
        Assert.AreEqual("https://sso.example.com/a?b=c", ((WebAuthRequest)ManagementProtocol.Parse(">INFOMSG:WEB_AUTH::https://sso.example.com/a?b=c")).Url);
        Assert.AreEqual("https://x.example/y", ((WebAuthRequest)ManagementProtocol.Parse(">INFOMSG:OPEN_URL:https://x.example/y")).Url);
        var cr = (CrTextRequest)ManagementProtocol.Parse(">INFOMSG:CR_TEXT:R,E:Enter your OTP");
        Assert.IsTrue(cr.Echo);
        Assert.AreEqual("Enter your OTP", cr.Text);
    }

    [TestMethod]
    public void Credentials_AreQuoted_And_LongPasswordsUseBase64Lines()
    {
        Assert.AreEqual("password \"Auth\" \"a\\\"b\\\\c\"", ManagementProtocol.CredentialCommand("password", "Auth", "a\"b\\c").Single());
        var lines = ManagementProtocol.CredentialCommand("password", "Auth", new string('x', 300));
        Assert.AreEqual("password \"Auth\"", lines[0]);
        Assert.AreEqual("END", lines[^1]);
        Assert.AreEqual(new string('x', 300), System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(string.Concat(lines.Skip(1).SkipLast(1)))));
    }

    [TestMethod]
    public void ServiceReply_IsParsed()
    {
        var (error, pid, text) = InteractiveService.ParseReply("0x00000000\n0x00001a2b\nProcess ID");
        Assert.AreEqual(0u, error);
        Assert.AreEqual("0x00001a2b", pid);
        Assert.AreEqual("Process ID", text);
        Assert.AreEqual(0x20000001u, InteractiveService.ParseReply("0x20000001\nUser has no permission\n").Error);
    }

    [TestMethod]
    public void Import_CopiesOnlySafeRelativeFiles()
    {
        string[] config =
        [
            "client", "ca ca.crt", "cert \"my cert.crt\"", "key ..\\secret.key", "tls-auth C:\\keys\\ta.key 1",
            "tls-crypt tc.key", "<ca>", "auth-user-pass", "# key commented.key", "pkcs12 sub/dir.p12",
        ];
        CollectionAssert.AreEqual(new[] { "ca.crt", "my cert.crt", "tc.key" }, ProfileStore.ReferencedFiles(config).ToArray());
    }

    [TestMethod]
    public void Daily_FillsEmptyDays()
    {
        var now = DateTimeOffset.Now;
        var sessions = new[]
        {
            new SessionRecord("a", "A", now.AddHours(-1), now, 100, 10),
            new SessionRecord("a", "A", now.AddDays(-2).AddHours(-1), now.AddDays(-2), 50, 5),
        };
        var daily = TrafficHistory.Daily(sessions, 7);
        Assert.HasCount(7, daily);
        Assert.AreEqual(100, daily[^1].BytesIn);
        Assert.AreEqual(0, daily[^2].BytesIn);
        Assert.AreEqual(50, daily[^3].BytesIn);
    }
}
