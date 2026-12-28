using Conduit.Core.OpenVpn;

namespace Conduit.Core.Tests;

[TestClass]
public class OpenVpnVersionTests
{
    [TestMethod]
    [DataRow("Found OpenVPN [OpenVPNTechnologies.OpenVPN]\r\nVersion: 2.7.1001\r\nPublisher: OpenVPN, Inc.\r\n")]
    [DataRow("   - \r   \\ \r\nGevonden OpenVPN [OpenVPNTechnologies.OpenVPN]\r\nVersie: 2.7.1001\r\nUitgever: OpenVPN, Inc.\r\n")]
    [DataRow("已找到 OpenVPN [OpenVPNTechnologies.OpenVPN]\n版本：2.7.1001\n发布者：OpenVPN, Inc.\n")]
    public void TheVersionIsReadInAnyLanguage(string output) =>
        Assert.AreEqual(new Version(2, 7, 1001), OpenVpnVersions.FromWinget(output));

    [TestMethod]
    [DataRow("")]
    [DataRow("No package found matching input criteria.")]
    [DataRow("Release Notes:\n  Up to 2.7.8, openvpn.exe would ignore --route-method\n  Fixed in: 2.7.9\nRelease Date: 2026-12-02\n")]
    public void OtherOutputHasNoVersion(string output) => Assert.IsNull(OpenVpnVersions.FromWinget(output));

    [TestMethod]
    public void VersionsAreShownAsOpenVpnWritesThem()
    {
        Assert.AreEqual("2.7.10", OpenVpnVersions.Text(new Version(2, 7, 1001)));
        Assert.AreEqual("2.6.0", OpenVpnVersions.Text(new Version(2, 6, 5)));
        Assert.AreEqual(("2.6.14", "2.7.10"), OpenVpnVersions.Texts(new Version(2, 6, 1401), new Version(2, 7, 1001)));
        Assert.AreEqual(("2.7.10 (build 1)", "2.7.10 (build 2)"), OpenVpnVersions.Texts(new Version(2, 7, 1001), new Version(2, 7, 1002)));
    }

    [TestMethod]
    public void OpenVpnConnectIsAnotherProgram()
    {
        Assert.IsTrue(OpenVpnVersions.IsOpenVpn("OpenVPN", "OpenVPN, Inc."));
        Assert.IsTrue(OpenVpnVersions.IsOpenVpn("OpenVPN 2.6.14-I001 amd64", "OpenVPN, Inc."));
        Assert.IsFalse(OpenVpnVersions.IsOpenVpn("OpenVPN Connect", "OpenVPN Inc."));
        Assert.IsFalse(OpenVpnVersions.IsOpenVpn("OpenVPN", "Someone else"));
        Assert.IsFalse(OpenVpnVersions.IsOpenVpn(null, null));
    }
}
