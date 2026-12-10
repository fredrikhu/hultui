using System.Net;
using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// Smaller copies (docs/design/OFFLINE-DOWNLOADS.md §2, slice 4): the server's HLS playlists read, the
/// segments joined in order into one file, a cut copy continued at its next segment, a changed playlist
/// started over, and the server's transcode stopped at the end.
/// </summary>
public sealed class SmallerCopyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "aperture-copy-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static readonly Uri At = new("http://jellyfin.test:8096/videos/m1/master.m3u8?playSessionId=p1&api_key=k");

    // ── The playlists ────────────────────────────────────────────────────

    [Fact]
    public void AMasterPlaylist_NamesItsFirstVariant_ResolvedBesideIt()
    {
        const string master = "#EXTM3U\n#EXT-X-STREAM-INF:PROGRAM-ID=1,BANDWIDTH=4192000,RESOLUTION=1280x720\n"
                              + "main.m3u8?playSessionId=p1&api_key=k\n";
        Assert.True(HlsPlaylist.IsMaster(master));
        Assert.Equal(new Uri("http://jellyfin.test:8096/videos/m1/main.m3u8?playSessionId=p1&api_key=k"),
            HlsPlaylist.FirstVariant(master, At));
    }

    [Fact]
    public void AMediaPlaylist_ListsItsSegmentsInOrder()
    {
        var at = new Uri("http://jellyfin.test:8096/videos/m1/main.m3u8?playSessionId=p1");
        const string media = "#EXTM3U\r\n#EXT-X-PLAYLIST-TYPE:VOD\r\n#EXT-X-VERSION:3\r\n#EXT-X-TARGETDURATION:3\r\n"
                             + "#EXT-X-MEDIA-SEQUENCE:0\r\n#EXTINF:3.0000, nodesc\r\nhls1/main/0.ts?runtimeTicks=0\r\n"
                             + "#EXTINF:3.0000, nodesc\r\nhls1/main/1.ts?runtimeTicks=30000000\r\n"
                             + "#EXTINF:1.5000, nodesc\r\nhls1/main/2.ts?runtimeTicks=60000000\r\n#EXT-X-ENDLIST\r\n";
        Assert.False(HlsPlaylist.IsMaster(media));
        var parsed = HlsPlaylist.Media(media, at)!;
        Assert.Null(parsed.Init);
        Assert.Equal(
            ["http://jellyfin.test:8096/videos/m1/hls1/main/0.ts?runtimeTicks=0",
             "http://jellyfin.test:8096/videos/m1/hls1/main/1.ts?runtimeTicks=30000000",
             "http://jellyfin.test:8096/videos/m1/hls1/main/2.ts?runtimeTicks=60000000"],
            parsed.Segments.Select(u => u.ToString()));
    }

    [Fact]
    public void AnFmp4Playlist_HasItsInitSegment()
    {
        const string media = "#EXTM3U\n#EXT-X-MAP:URI=\"hls1/main/-1.mp4?x=1\"\n#EXTINF:3,\nhls1/main/0.mp4\n#EXT-X-ENDLIST\n";
        var parsed = HlsPlaylist.Media(media, At)!;
        Assert.Equal(new Uri("http://jellyfin.test:8096/videos/m1/hls1/main/-1.mp4?x=1"), parsed.Init);
        Assert.Single(parsed.Segments);
    }

    [Theory]
    [InlineData("#EXTM3U\n#EXTINF:3,\n0.ts\n")]                                         // no end: a live playlist
    [InlineData("#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\"\n#EXTINF:3,\n0.ts\n#EXT-X-ENDLIST\n")]
    [InlineData("#EXTM3U\n#EXTINF:3,\n#EXT-X-BYTERANGE:100@0\n0.ts\n#EXT-X-ENDLIST\n")]
    [InlineData("#EXTM3U\n#EXT-X-ENDLIST\n")]                                           // nothing in it
    [InlineData("#EXTM3U\n#EXTINF:3,\nfile:///etc/passwd\n#EXT-X-ENDLIST\n")]           // not the server's
    public void APlaylistNoDownloadCanJoin_IsRefused(string media) => Assert.Null(HlsPlaylist.Media(media, At));

    // ── The sizes ────────────────────────────────────────────────────────

    [Fact]
    public void ACopysSize_IsItsBitrateOverTheRuntime_AndNoCopyIsTallerThanTheFile()
    {
        // 720p: 4 Mbps of picture and 192 kbps of sound, for an hour: about 1.9 GB.
        Assert.Equal(1_886_400_000, DownloadQualities.Estimate(DownloadQuality.Copy720, TimeSpan.FromHours(1)));
        Assert.Null(DownloadQualities.Estimate(DownloadQuality.Original, TimeSpan.FromHours(1)));
        Assert.Null(DownloadQualities.Estimate(DownloadQuality.Copy480, null));

        var choices = new DownloadChoices(1_000_000, TimeSpan.FromHours(1), 720, [], []);
        Assert.Equal([DownloadQuality.Copy720, DownloadQuality.Copy480], choices.Copies);
        // A small file still gets the smallest copy.
        Assert.Equal([DownloadQuality.Copy480], (choices with { VideoHeight = 360 }).Copies);
        Assert.Equal(DownloadQualities.Copies, (choices with { VideoHeight = null }).Copies);
    }

    [Fact]
    public void TheCopysAudio_IsThePreferredLanguage_ElseTheFilesDefault()
    {
        var choices = new DownloadChoices(null, null, 1080,
        [
            new DownloadTrack(1, "English - 5.1 - Default", "eng", true),
            new DownloadTrack(2, "Japanese - Stereo", "jpn", false),
        ], []);
        Assert.Equal(2, choices.PreferredAudio("JPN")!.Index);
        Assert.Equal(1, choices.PreferredAudio("swe")!.Index);
        Assert.Equal(1, choices.PreferredAudio(null)!.Index);
    }

    // ── The queue ────────────────────────────────────────────────────────

    private static FakeMediaLibrary Server(string id = "m1")
    {
        var library = new FakeMediaLibrary().AddLibrary("movies", "Films");
        library.AddMovie(id, "Stonereach", "movies", 1979, 162);
        library.Update(library.Item(id)! with { PrimaryImageTag = "p1", BackdropImageTag = "b1", Overview = "A fixture." });
        return library;
    }

    private DownloadQueue NewQueue(FakeHlsServer server, FakeMediaLibrary library, DownloadQueueTests.FakePlatform? platform = null)
    {
        platform ??= new DownloadQueueTests.FakePlatform(_root);
        var catalog = new DownloadCatalog(_root, library.Server.Id, library.User.Id.ToString("N"));
        return new DownloadQueue(catalog, platform, server)
        {
            RetryDelays = [TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20)],
        };
    }

    private static async Task Until(Func<bool> condition, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) Assert.Fail("Timed out waiting for " + what);
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task ASmallerCopy_JoinsItsSegmentsInOrder_AndStopsTheServersTranscode()
    {
        var library = Server();
        var server = new FakeHlsServer(segments: 6);
        using var queue = NewQueue(server, library);
        var request = new DownloadRequest(DownloadQuality.Copy720, AudioStreamIndex: 2);
        Assert.True(queue.Enqueue(library.Item("m1")!, request: request));
        // Before a byte, the size is the bitrate's guess over the film's 162 minutes. Read before the
        // queue has a server: with one, three segments in, the guess gives way to what they weigh.
        Assert.Equal(DownloadQualities.Estimate(DownloadQuality.Copy720, TimeSpan.FromMinutes(162)),
            queue.Catalog.Find("m1")!.TotalBytes);
        queue.Attach(library);
        await Until(() => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the copy");

        var record = queue.Catalog.Find("m1")!;
        Assert.Equal("video.ts", record.FileName);
        Assert.Equal(DownloadQuality.Copy720, record.Quality);
        Assert.Equal(2, record.AudioStreamIndex);
        Assert.Equal(6, record.SegmentCount);
        Assert.Equal(6, record.SegmentsDone);
        Assert.Equal(server.Joined, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.ts")));
        Assert.Equal(server.Joined.Length, record.TotalBytes);
        Assert.Equal(1, record.Progress);
        Assert.False(File.Exists(queue.Catalog.PathOf("m1", "video.ts.part")));
        Assert.True(record.HasPoster);

        // Asked as chosen, with the session's header on every request.
        Assert.Equal(("m1", request), Assert.Single(library.CopyRequests));
        Assert.All(server.Requests, r => Assert.Equal("MediaBrowser Token=\"test-token\"", r.Authorization));
        Assert.Equal([0, 1, 2, 3, 4, 5], server.SegmentsAsked);
        // The server's transcode stopped, for this copy's session.
        await Until(() => server.Stops.Count == 1, "the stop");
        Assert.Equal("copy-1", server.Stops[0]);
    }

    [Fact]
    public async Task ACopyCutInASegment_GoesOnAtThatSegment_WithANewTranscode()
    {
        var library = Server();
        var server = new FakeHlsServer(segments: 6) { CutSegment = 3 };
        using var queue = NewQueue(server, library);
        queue.Attach(library);
        Assert.True(queue.Enqueue(library.Item("m1")!, request: new DownloadRequest(DownloadQuality.Copy480)));
        await Until(() => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the copy");

        // The joined segments were kept; the cut one's half was dropped and asked for again.
        Assert.Equal([0, 1, 2, 3, 3, 4, 5], server.SegmentsAsked);
        Assert.Equal(server.Joined, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.ts")));
        Assert.Equal(2, library.CopyRequests.Count);
        await Until(() => server.Stops.Count == 2, "both stops");
        Assert.Equal(["copy-1", "copy-2"], server.Stops.Order());
    }

    [Fact]
    public async Task APausedCopy_ResumesAtItsNextSegment_AfterTheAppStartsAgain()
    {
        var library = Server();
        var server = new FakeHlsServer(segments: 6) { HoldSegment = 4 };
        using (var queue = NewQueue(server, library))
        {
            queue.Attach(library);
            Assert.True(queue.Enqueue(library.Item("m1")!, request: new DownloadRequest(DownloadQuality.Copy1080)));
            await Until(() => queue.Catalog.Find("m1")?.SegmentsDone == 4, "four segments");
            queue.Pause("m1");
            await Until(() => queue.Catalog.Find("m1")?.State == DownloadState.Paused, "the pause");
            Assert.Equal(4.0 / 6, queue.Catalog.Find("m1")!.Progress);
        }
        await Until(() => server.Stops.Count == 1, "the paused copy's stop");

        // A new queue over the same folder, as the next start of the app: the record on disk says where.
        server.HoldSegment = null;
        using (var queue = NewQueue(server, library))
        {
            queue.Attach(library);
            queue.Resume("m1");
            await Until(() => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the rest of the copy");
            Assert.Equal(server.Joined, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.ts")));
        }
        Assert.Equal([0, 1, 2, 3, 4, 4, 5], server.SegmentsAsked);
    }

    [Fact]
    public async Task ACopyWhosePlaylistChanged_StartsOver()
    {
        // The server's segment length changed between two attempts: the joins would not line up.
        var library = Server();
        var server = new FakeHlsServer(segments: 6) { CutSegment = 3, AfterCut = 8 };
        using var queue = NewQueue(server, library);
        queue.Attach(library);
        Assert.True(queue.Enqueue(library.Item("m1")!, request: new DownloadRequest(DownloadQuality.Copy720)));
        await Until(() => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the copy");

        Assert.Equal([0, 1, 2, 3, 0, 1, 2, 3, 4, 5, 6, 7], server.SegmentsAsked);
        Assert.Equal(server.Joined, await File.ReadAllBytesAsync(queue.Catalog.PathOf("m1", "video.ts")));
        Assert.Equal(8, queue.Catalog.Find("m1")!.SegmentCount);
    }

    [Fact]
    public async Task ASegmentTheServerLost_IsTriedAgain_ButARefusedCopyFails()
    {
        var library = Server();
        var server = new FakeHlsServer(segments: 3) { MissingOnce = 1 };
        using (var queue = NewQueue(server, library))
        {
            queue.Attach(library);
            Assert.True(queue.Enqueue(library.Item("m1")!, request: new DownloadRequest(DownloadQuality.Copy720)));
            await Until(() => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the copy");
            Assert.Equal([0, 1, 1, 2], server.SegmentsAsked);
        }

        // A user the server does not let make copies: the download fails with why, and asks nothing.
        var refused = Server("m2");
        refused.AllowSmallerCopies = false;
        var none = new FakeHlsServer(segments: 3);
        using (var queue = NewQueue(none, refused))
        {
            queue.Attach(refused);
            Assert.True(queue.Enqueue(refused.Item("m2")!, request: new DownloadRequest(DownloadQuality.Copy720)));
            await Until(() => queue.Catalog.Find("m2")?.State == DownloadState.Failed, "the failure");
            Assert.Empty(none.SegmentsAsked);
        }
    }

    [Fact]
    public async Task ACopy_SavesTheTextSubtitlesBesideIt()
    {
        var library = Server();
        library.AddSubtitle("m1", 4, "eng", "Subtitles");
        var server = new FakeHlsServer(segments: 2);
        using var queue = NewQueue(server, library);
        queue.Attach(library);
        Assert.True(queue.Enqueue(library.Item("m1")!, request: new DownloadRequest(DownloadQuality.Copy720)));
        await Until(() => queue.Catalog.Find("m1")?.State == DownloadState.Done, "the copy");
        var saved = Assert.Single(queue.Catalog.Find("m1")!.Subtitles);
        Assert.Equal(4, saved.Index);
        Assert.Single(queue.Catalog.SubtitlesOf(queue.Catalog.Find("m1")!));
    }

    /// <summary>
    /// A Jellyfin transcode as the queue sees it: the master playlist, its one variant, the variant's
    /// segments (each its own bytes), the pictures, subtitles, and the stop.
    /// </summary>
    internal sealed class FakeHlsServer(int segments) : HttpMessageHandler
    {
        private readonly object _gate = new();
        private readonly List<int> _asked = [];
        private readonly List<string> _stops = [];
        private readonly List<DownloadQueueTests.FakeFileServer.Seen> _requests = [];
        private bool _cut;
        private int _missingDone;

        /// <summary>The segments the playlist lists.</summary>
        public int Segments { get; private set; } = segments;

        /// <summary>This segment's body breaks half-way, once.</summary>
        public int? CutSegment { get; set; }

        /// <summary>After the cut, the playlist lists this many segments.</summary>
        public int? AfterCut { get; set; }

        /// <summary>This segment's answer waits until the request is cancelled.</summary>
        public int? HoldSegment { get; set; }

        /// <summary>This segment is not found, once: its transcode was stopped under it.</summary>
        public int? MissingOnce { get; set; }

        public IReadOnlyList<int> SegmentsAsked { get { lock (_gate) return _asked.ToList(); } }
        public IReadOnlyList<string> Stops { get { lock (_gate) return _stops.ToList(); } }
        public IReadOnlyList<DownloadQueueTests.FakeFileServer.Seen> Requests { get { lock (_gate) return _requests.ToList(); } }

        /// <summary>Every segment's bytes, in order: what the joined file must be.</summary>
        public byte[] Joined => [.. Enumerable.Range(0, Segments).SelectMany(Segment)];

        private static byte[] Segment(int index)
        {
            var bytes = new byte[20_000 + index * 1_000];
            new Random(index + 7).NextBytes(bytes);
            return bytes;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var path = uri.AbsolutePath;
            lock (_gate)
                _requests.Add(new DownloadQueueTests.FakeFileServer.Seen(path, null, null,
                    request.Headers.TryGetValues("Authorization", out var auth) ? auth.FirstOrDefault() : null));

            if (request.Method == HttpMethod.Delete && path.Equals("/Videos/ActiveEncodings", StringComparison.OrdinalIgnoreCase))
            {
                var session = System.Web.HttpUtility.ParseQueryString(uri.Query)["playSessionId"] ?? "";
                lock (_gate) _stops.Add(session);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (path.Contains("/Images/"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF]) };
            if (path.Contains("/Subtitles/"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("1\n00:00:01,000 --> 00:00:02,000\nHello\n") };
            if (path.EndsWith("/master.m3u8", StringComparison.Ordinal))
                return Text($"#EXTM3U\n#EXT-X-STREAM-INF:PROGRAM-ID=1,BANDWIDTH=4192000\nmain.m3u8{uri.Query}\n");
            if (path.EndsWith("/main.m3u8", StringComparison.Ordinal))
            {
                var lines = new List<string> { "#EXTM3U", "#EXT-X-PLAYLIST-TYPE:VOD", "#EXT-X-TARGETDURATION:3" };
                for (int i = 0; i < Segments; i++) { lines.Add("#EXTINF:3.0000, nodesc"); lines.Add($"hls1/main/{i}.ts{uri.Query}"); }
                lines.Add("#EXT-X-ENDLIST");
                return Text(string.Join("\n", lines) + "\n");
            }
            if (path.Contains("/hls1/main/") && path.EndsWith(".ts", StringComparison.Ordinal)
                && int.TryParse(Path.GetFileNameWithoutExtension(path), out int index))
            {
                lock (_gate) _asked.Add(index);
                if (index == MissingOnce && Interlocked.Exchange(ref _missingDone, 1) == 0)
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                if (index == HoldSegment)
                {
                    await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                }
                var body = Segment(index);
                Stream stream = new MemoryStream(body);
                if (index == CutSegment && !_cut)
                {
                    _cut = true;
                    if (AfterCut is { } after) Segments = after;
                    stream = new CutStream(body, body.Length / 2);
                }
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) };
                response.Content.Headers.ContentLength = body.Length;
                return response;
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Text(string text) =>
            new(HttpStatusCode.OK) { Content = new StringContent(text) };

        /// <summary>A body that breaks (an IOException, as a dropped socket) after <paramref name="at"/> bytes.</summary>
        private sealed class CutStream(byte[] body, int at) : Stream
        {
            private int _at;

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_at >= at) throw new IOException("The connection was reset");
                int n = Math.Min(count, at - _at);
                Array.Copy(body, _at, buffer, offset, n);
                _at += n;
                return n;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => body.Length;
            public override long Position { get => _at; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
