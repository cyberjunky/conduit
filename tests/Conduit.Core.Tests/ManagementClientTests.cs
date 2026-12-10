using System.Net;
using System.Net.Sockets;
using System.Text;
using Conduit.Core.OpenVpn;

namespace Conduit.Core.Tests;

[TestClass]
public sealed class ManagementClientTests
{
    /// <summary>
    /// openvpn loses a command sent while the previous one is unanswered (seen with username + password):
    /// the client must hold each command until the one before it got SUCCESS or ERROR.
    /// </summary>
    [TestMethod]
    public async Task Commands_AreSentOneAtATime()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(cts.Token);
            var stream = socket.GetStream();
            var reader = new StreamReader(stream, Encoding.UTF8);
            var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
            var seen = new List<string>();
            foreach (string reply in (string[])["ENTER PASSWORD:SUCCESS: password is correct", "SUCCESS: 'Auth' username entered, but not yet verified", "SUCCESS: 'Auth' password entered, but not yet verified"])
            {
                seen.Add((await reader.ReadLineAsync(cts.Token))!);
                await Task.Delay(200, cts.Token);
                Assert.IsFalse(stream.DataAvailable, $"A command arrived before “{seen[^1]}” was answered.");
                await writer.WriteLineAsync(reply);
            }
            return seen;
        }, cts.Token);

        await using var client = await ManagementClient.ConnectAsync(port, "secret", cts.Token);
        var reading = Task.Run(async () =>
        {
            int answers = 0;
            await foreach (var m in client.ReadAllAsync(cts.Token))
                if (m is CommandResult && ++answers == 3) break;
        }, cts.Token);
        await client.SendCommandAsync(ManagementProtocol.CredentialCommand("username", "Auth", "bob"));
        await client.SendCommandAsync(ManagementProtocol.CredentialCommand("password", "Auth", "pw"));

        var seen = await server;
        await reading;
        listener.Stop();
        CollectionAssert.AreEqual(new[] { "secret", "username \"Auth\" \"bob\"", "password \"Auth\" \"pw\"" }, seen);
    }
}
