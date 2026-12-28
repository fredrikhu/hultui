using System.Globalization;
using System.Net;
using System.Text;
using Aperture.Core;
using Jellyfin.Sdk;
using Jellyfin.Sdk.Generated.Models;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// An item's metadata between the server and the Metadata page: what comes in as JSON, what goes out as a
/// refresh, and the words the page puts them in. A server that answers from here, so what is read is what
/// a Jellyfin 12.4 sends.
/// </summary>
public class MetadataTests
{
    private const string FilmId = "1e2c7967a01c49188f978bcf30aa8448";

    private const string Film = """
        {"Name":"Landfall","OriginalTitle":"Landkänning","Id":"1e2c7967a01c49188f978bcf30aa8448","Etag":"aaa","Type":"Movie",
         "DateCreated":"2026-11-03T20:04:00.0000000Z","PremiereDate":"1979-05-25T00:00:00.0000000Z","CriticRating":92,"CommunityRating":7.9,
         "ExternalUrls":[{"Name":"IMDb","Url":"https://www.imdb.com/title/tt0000001"},{"Name":"Odd","Url":"file:///C:/Windows/System32/calc.exe"},
                         {"Name":"Broken","Url":"not an address"}],
         "ProviderIds":{"Tmdb":"1","Imdb":"tt0000001"},"Taglines":["Nothing drifts for ever."],"Genres":["Drama"],"Tags":["sea","memory"],
         "Studios":[{"Name":"Northlight","Id":"1e2c7967a01c49188f978bcf30aa8449"}],"ProductionLocations":["Sweden"],
         "LockData":false,"LockedFields":["Overview"],"Path":"/media/films/Landfall.mkv","RunTimeTicks":61800000000,
         "MediaSources":[{"Name":"Landfall","Container":"mkv","Path":"/media/films/Landfall.mkv","Size":63700000000,"Bitrate":54200000,
          "RunTimeTicks":61800000000,"MediaStreams":[
           {"Type":"Video","Codec":"hevc","Profile":"Main 10","Width":3840,"Height":1634,"ReferenceFrameRate":23.976025,"BitDepth":10,
            "BitRate":49100000,"VideoRangeType":"DOVIWithHDR10","AspectRatio":"2.35:1","IsInterlaced":false},
           {"Type":"Audio","Codec":"truehd","Profile":"Dolby TrueHD + Dolby Atmos","Language":"swe","LocalizedLanguage":"Swedish",
            "ChannelLayout":"7.1","Channels":8,"SampleRate":48000,"BitDepth":24,"BitRate":4300000,"IsDefault":true},
           {"Type":"Subtitle","Codec":"PGSSUB","Language":"eng","LocalizedLanguage":"English","IsForced":true,"Width":1920,"Height":1080},
           {"Type":"EmbeddedImage","Codec":"mjpeg","Width":600,"Height":900}]}]}
        """;

    [Fact]
    public async Task AFilmsMetadata_IsReadWhole()
    {
        using var library = Server(_ => Film, out var asked);

        var read = await library.GetMetadataAsync(FilmId);

        Assert.True(read.Ok, read.Failure?.Message);
        var film = read.Value;
        Assert.StartsWith("GET /Items/" + FilmId, Assert.Single(asked).Replace("-", ""), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Landfall", film.Item.Name);
        Assert.Equal("Landkänning", film.OriginalTitle);
        Assert.Equal("Nothing drifts for ever.", film.Tagline);
        Assert.Equal(92, film.CriticRating);
        Assert.Equal(["Northlight"], film.Studios);
        Assert.Equal(["sea", "memory"], film.Tags);
        Assert.Equal(["Sweden"], film.Countries);
        Assert.Equal([new ProviderId("Imdb", "tt0000001"), new ProviderId("Tmdb", "1")], film.Ids);
        Assert.False(film.Locked);
        Assert.Equal(["Overview"], film.LockedFields);
        Assert.Equal("/media/films/Landfall.mkv", film.Path);

        var file = Assert.Single(film.Files);
        Assert.Equal(63_700_000_000, file.Size);
        Assert.Equal(TimeSpan.FromMinutes(103), file.RunTime);
        // The cover picture in the file is no track.
        Assert.Equal([MediaTrackKind.Video, MediaTrackKind.Audio, MediaTrackKind.Subtitle], file.Tracks.Select(t => t.Kind));
        Assert.Equal("Dolby Vision with HDR10", file.Tracks[0].DynamicRange);
        Assert.Null(file.Tracks[2].Width);   // the size a picture subtitle was drawn at
    }

    /// <summary>A link is handed to the desktop, which would start a program as gladly as it opens a page.</summary>
    [Fact]
    public async Task OnlyWebAddresses_AreLinks()
    {
        using var library = Server(_ => Film, out _);

        var film = (await library.GetMetadataAsync(FilmId)).Value;

        Assert.Equal(new MetadataLink("IMDb", new Uri("https://www.imdb.com/title/tt0000001")), Assert.Single(film.Links));

        var opened = new List<Uri>();
        var before = WebLink.Opener;
        WebLink.Opener = (url, _) => { opened.Add(url); return null; };
        try
        {
            Assert.NotNull(WebLink.Open(new Uri("file:///C:/Windows/System32/calc.exe"), null));
            Assert.Null(WebLink.Open(film.Links[0].Url, null));
            Assert.Equal([film.Links[0].Url], opened);
        }
        finally { WebLink.Opener = before; }
    }

    /// <summary>What Jellyfin's own dialog sends for each way, by its source: a scan is the server's
    /// Default and touches no picture, whatever the switches say.</summary>
    [Theory]
    [InlineData(MetadataRefreshKind.Scan, true, "Default", "false", "false")]
    [InlineData(MetadataRefreshKind.Missing, false, "FullRefresh", "false", "false")]
    [InlineData(MetadataRefreshKind.Missing, true, "FullRefresh", "false", "true")]
    [InlineData(MetadataRefreshKind.ReplaceAll, true, "FullRefresh", "true", "true")]
    public async Task ARefresh_IsAskedForAsJellyfinsOwnClientDoes(MetadataRefreshKind kind, bool pictures, string mode, string metadata, string images)
    {
        using var library = Server(_ => null, out var asked);

        var result = await library.RefreshMetadataAsync(FilmId, new MetadataRefresh(kind, pictures, pictures));

        Assert.True(result.Ok, result.Failure?.Message);
        var (path, query) = Split(Assert.Single(asked));
        Assert.Equal($"POST /Items/{FilmId}/Refresh", path.Replace("-", ""), ignoreCase: true);
        Assert.Equal(mode, query["metadataRefreshMode"]);
        Assert.Equal(mode, query["imageRefreshMode"]);
        Assert.Equal(metadata, query["replaceAllMetadata"], ignoreCase: true);
        Assert.Equal(images, query["replaceAllImages"], ignoreCase: true);
        Assert.Equal(images, query["regenerateTrickplay"], ignoreCase: true);
    }

    [Theory]
    [InlineData("""{"Id":"1e2c7967a01c49188f978bcf30aa8448","Policy":{"IsAdministrator":true}}""", true)]
    [InlineData("""{"Id":"1e2c7967a01c49188f978bcf30aa8448","Policy":{"IsAdministrator":false}}""", false)]
    [InlineData("""{"Id":"1e2c7967a01c49188f978bcf30aa8448"}""", false)]
    public async Task OnlyAnAdministrator_MayRefresh(string me, bool may)
    {
        using var library = Server(_ => me, out _);
        var answer = await library.CanRefreshMetadataAsync();
        Assert.True(answer.Ok, answer.Failure?.Message);
        Assert.Equal(may, answer.Value);
    }

    [Fact]
    public async Task TheStamp_IsTheItemsEtag_AskedForAlone()
    {
        using var library = Server(_ => $$"""{"Items":[{"Id":"{{FilmId}}","Etag":"bbb"}],"TotalRecordCount":0,"StartIndex":0}""", out var asked);

        Assert.Equal("bbb", (await library.GetMetadataStampAsync(FilmId)).Value);

        var (_, query) = Split(Assert.Single(asked));
        Assert.Equal("Etag", query["fields"]);
        Assert.Equal("false", query["enableUserData"], ignoreCase: true);
    }

    [Fact]
    public async Task AnItemThatIsGone_HasNoStamp()
    {
        using var library = Server(_ => """{"Items":[],"TotalRecordCount":0,"StartIndex":0}""", out _);
        Assert.Equal(ApertureFailureKind.NotFound, (await library.GetMetadataStampAsync(FilmId)).Failure?.Kind);
    }

    /// <summary>The words, for the values a real library has (a tally of 168 files on the lab server).</summary>
    [Fact]
    public void Tracks_AreSaidInWords()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            MediaFileTrack Audio(string? codec, string? profile, string? layout, int? channels = null) =>
                new(MediaTrackKind.Audio) { Language = "English", Codec = codec, Profile = profile, ChannelLayout = layout, Channels = channels };

            Assert.Equal("English · AAC LC stereo", MetadataText.Headline(Audio("aac", "LC", "stereo")));
            Assert.Equal("English · Dolby Digital Plus 5.1", MetadataText.Headline(Audio("eac3", null, "5.1(side)")));
            Assert.Equal("English · DTS-HD MA 7.1", MetadataText.Headline(Audio("dts", "DTS-HD MA", "7.1")));
            Assert.Equal("English · Dolby TrueHD + Dolby Atmos 7.1", MetadataText.Headline(Audio("truehd", "Dolby TrueHD + Dolby Atmos", "7.1")));
            Assert.Equal("English · Opus 6 channels", MetadataText.Headline(Audio("opus", null, null, 6)));
            Assert.Equal("Unknown language · NEWCODEC", MetadataText.Headline(new(MediaTrackKind.Audio) { Codec = "newcodec" }));

            var video = new MediaFileTrack(MediaTrackKind.Video)
            {
                Width = 3840, Height = 1634, Codec = "hevc", Profile = "Main 10", FrameRate = 23.976025, DynamicRange = "HDR10", BitDepth = 10, BitRate = 49_100_000,
            };
            Assert.Equal("3840 × 1634 · HEVC Main 10", MetadataText.Headline(video));
            Assert.Equal("23.976 fps · HDR10 · 10 bit · 49.1 Mbps", MetadataText.Details(video));

            var subtitle = new MediaFileTrack(MediaTrackKind.Subtitle) { Language = "Swedish", Codec = "subrip", Forced = true, External = true };
            Assert.Equal("Swedish · SRT", MetadataText.Headline(subtitle));
            Assert.Equal("forced · a file of its own", MetadataText.Details(subtitle));

            // Not twice, where the title says it.
            Assert.Equal("Forced · default", MetadataText.Details(subtitle with { Title = "Forced", External = false, Default = true }));
            Assert.Equal("English (SDH)", MetadataText.Details(new(MediaTrackKind.Subtitle) { Title = "English (SDH)", HearingImpaired = true }));

            Assert.Equal("640 kbps", MetadataText.BitRate(640_000));
            Assert.Null(MetadataText.BitRate(0));
            // Midnight UTC is a date with no time, not the evening before.
            Assert.Equal("25 May 1979", MetadataText.Day(new DateTimeOffset(1979, 5, 25, 0, 0, 0, TimeSpan.Zero)));
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    private static (string Path, Dictionary<string, string> Query) Split(string asked)
    {
        var parts = asked.Split('?', 2);
        var query = parts.Length < 2 ? [] : parts[1].Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]), StringComparer.OrdinalIgnoreCase);
        return (parts[0], query);
    }

    /// <summary>The real library over a server that answers with <paramref name="answer"/>'s JSON, or 204
    /// for null; <paramref name="asked"/> gets each request as "GET /path?query".</summary>
    internal static JellyfinLibrary Server(Func<string, string?> answer, out List<string> asked)
    {
        var log = asked = [];
        var device = DeviceIdentity.New("aperture-tests");
        var server = new ServerInfo("http://jellyfin.test:8096", "Test", "12.4.0", "test");
        var http = new HttpClient(new Handler(request =>
        {
            var what = $"{request.Method} {request.RequestUri!.PathAndQuery}";
            log.Add(what);
            return answer(what) is { } json
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        }));
        var adapter = JellyfinConnection.NewAdapter(new JellyfinAuthProvider(device, "token"), http, server.Address);
        return new JellyfinLibrary(server, new SignedInUser(Guid.NewGuid(), "tester", "token", null), device,
            new JellyfinApiClient(adapter), adapter, http);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }
}
