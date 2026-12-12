using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// Windows shares on Linux (<see cref="SmbShares"/>): which typed paths name one, and what Samba's
/// client and GNOME's gio answer, read into the pane's states. The answers are the programs' own,
/// as they print them; browsing and opening one is <see cref="ServerBrowseTests"/>.
/// </summary>
[Collection(ServerBrowseTests.Network)]
public class SmbSharesTests
{
    [Theory]
    [InlineData("smb://nas", "nas", null, "")]
    [InlineData("smb://nas/", "nas", null, "")]
    [InlineData("SMB://nas/Media", "nas", "Media", "")]
    [InlineData("smb://nas/Media/Films/2024", "nas", "Media", "Films/2024")]
    [InlineData("//nas/Media/Films", "nas", "Media", "Films")]
    [InlineData(@"\\nas\Media\Films", "nas", "Media", "Films")]
    [InlineData("smb://192.168.0.5//Media//", "192.168.0.5", "Media", "")]
    public void AServerOrShareIsReadInEachSpelling(string typed, string host, string? share, string rest)
    {
        var location = SmbShares.Parse(typed);

        Assert.Equal(new SmbShares.Location(host, share, rest), location);
    }

    [Theory]
    [InlineData("/home/me")]
    [InlineData("smb://")]
    [InlineData("//")]
    [InlineData(@"\\?\C:\Windows")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData("relative/path")]
    [InlineData("")]
    public void AnythingElseIsNot(string typed) => Assert.Null(SmbShares.Parse(typed));

    [Fact]
    public void ALocationIsWrittenTheLinuxWay()
    {
        Assert.Equal("smb://nas", new SmbShares.Location("nas", null, "").ToString());
        Assert.Equal("smb://nas/Media/Films", new SmbShares.Location("nas", "Media", "Films").ToString());
        Assert.Equal("smb://nas/Media", new SmbShares.Location("nas", "Media", "Films").SharePath);
    }

    // ── smbclient -g -L ──────────────────────────────────────────────────

    /// <summary>A Samba server on Debian, asked as a guest: printers and IPC$ are not folders.</summary>
    [Fact]
    public void TheDiskSharesAreTheFolders()
    {
        const string output = """
            Disk|print$|Printer Drivers
            Disk|Media|
            IPC|IPC$|IPC Service (Samba 4.22.11-Debian-4.22.11+dfsg-0+deb13u2)
            Disk|nobody|Home Directories
            Printer|laser|Office
            """;

        var listing = SmbShares.ParseSmbclient(0, output, "Anonymous login successful\nSMB1 disabled -- no workgroup available\n");

        Assert.Equal(ShareListStatus.Ok, listing.Status);
        Assert.Equal(["print$", "Media", "nobody"], listing.Shares);
    }

    [Theory]
    [InlineData(1, "", "session setup failed: NT_STATUS_ACCESS_DENIED", ShareListStatus.Denied)]
    [InlineData(1, "", "session setup failed: NT_STATUS_LOGON_FAILURE", ShareListStatus.Denied)]
    [InlineData(1, "", "do_connect: Connection to nas failed (Error NT_STATUS_IO_TIMEOUT)", ShareListStatus.Offline)]
    [InlineData(1, "", "do_connect: Connection to nas failed (Error NT_STATUS_UNSUCCESSFUL)", ShareListStatus.Offline)]
    [InlineData(-1, "", "timed out", ShareListStatus.Offline)]
    [InlineData(0, "IPC|IPC$|IPC Service\n", "", ShareListStatus.Empty)]
    public void WhatSambaSaysBecomesThePanesState(int exit, string stdout, string stderr, ShareListStatus expected) =>
        Assert.Equal(expected, SmbShares.ParseSmbclient(exit, stdout, stderr).Status);

    /// <summary>Asked as a guest, with nothing to type a password into: the program runs with no
    /// terminal, and a server that wants a name says Denied rather than waiting for one.</summary>
    [Fact]
    public void ServersAreAskedAsAGuest_ThenGioWhereSambaIsMissing()
    {
        var asked = new List<string>();
        SmbShares.RunOverride = (program, args) =>
        {
            asked.Add(program + " " + string.Join(' ', args));
            return program == "smbclient" ? null : (0, "Media/\nPublic\n", "");
        };
        try
        {
            var listing = SmbShares.List("nas");

            Assert.Equal(["smbclient -g -N -L //nas", "gio list smb://nas"], asked);
            Assert.Equal(["Media", "Public"], listing.Shares);
        }
        finally { SmbShares.RunOverride = null; }
    }

    [Theory]
    [InlineData(1, "gio: smb://nas/: Password required", ShareListStatus.Denied)]
    [InlineData(1, "gio: smb://nas/: Failed to retrieve share list from server: Connection refused", ShareListStatus.Offline)]
    public void WhatGioSaysBecomesThePanesState(int exit, string stderr, ShareListStatus expected) =>
        Assert.Equal(expected, SmbShares.ParseGioList(exit, "", stderr).Status);

    [Fact]
    public void GioSaysWhereItMountedAShare()
    {
        const string info = """
            display name: Media on nas
            name: /
            type: directory
            uri: smb://nas/Media/
            local path: /run/user/1000/gvfs/smb-share:server=nas,share=media
            attributes:
              standard::type: 2
            """;

        Assert.Equal("/run/user/1000/gvfs/smb-share:server=nas,share=media", SmbShares.ParseGioLocalPath(info));
        Assert.Null(SmbShares.ParseGioLocalPath("uri: smb://nas/Media/\n"));
    }
}
