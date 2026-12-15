using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using HultUI.Media.Mpv;
using Xunit;

namespace HultUI.Media.Backends.Tests;

/// <summary>
/// The loopback proxy FFmpeg fetches an https HLS playlist and its segments through when it has no
/// TLS (Android), without libmpv: what reaches the server and what comes back, against a local
/// server that records every request. Plain http:// to the server here; the proxy does not care
/// which, and the TLS is HttpClient's.
/// </summary>
public class MpvLoopbackProxyTests
{
    private const string Playlist = "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=4000000\nmain.m3u8?api_key=k\n";
    private static readonly byte[] Segment = MakeData(300_007);

    private static byte[] MakeData(int length)
    {
        var data = new byte[length];
        new Random(20261127).NextBytes(data);
        return data;
    }

    private static readonly HttpClient Ffmpeg = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static (OriginServer origin, MpvLoopbackProxy proxy) Start()
    {
        var origin = new OriginServer();
        origin.Files["/videos/x/master.m3u8"] = ("application/x-mpegURL", Encoding.ASCII.GetBytes(Playlist));
        origin.Files["/videos/x/hls1/main/0.ts"] = ("video/mp2t", Segment);
        return (origin, new MpvLoopbackProxy(new HttpClient()));
    }

    [Fact]
    public async Task APlaylistThroughTheProxy_ComesFromTheServer_AsItIs()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        string wrapped = proxy.Wrap(origin.Url("/videos/x/master.m3u8?api_key=k&MaxStreamingBitrate=4000000"));
        Assert.StartsWith($"http://127.0.0.1:{proxy.Port}/", wrapped);

        using var response = await Ffmpeg.GetAsync(wrapped);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-mpegURL", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Playlist, await response.Content.ReadAsStringAsync());
        Assert.Equal([("GET", "/videos/x/master.m3u8?api_key=k&MaxStreamingBitrate=4000000", null)], origin.Requests);
    }

    /// <summary>The segments a Jellyfin playlist names by relative URLs resolve, against the proxied
    /// playlist's address, to proxied addresses on the same server: what FFmpeg's HLS demuxer does.</summary>
    [Fact]
    public async Task ASegmentNamedRelativeToThePlaylist_ComesFromTheSameServer()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        var playlist = new Uri(proxy.Wrap(origin.Url("/videos/x/master.m3u8?api_key=k")));

        var segment = new Uri(playlist, "hls1/main/0.ts?runtimeTicks=0&api_key=k");
        using var response = await Ffmpeg.GetAsync(segment);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Segment, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(Segment.Length, response.Content.Headers.ContentLength);
        Assert.Equal(("GET", "/videos/x/hls1/main/0.ts?runtimeTicks=0&api_key=k", (string?)null), Assert.Single(origin.Requests));
    }

    [Fact]
    public async Task ARange_GoesToTheServer_AndItsPartialAnswerComesBack()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        var request = new HttpRequestMessage(HttpMethod.Get, proxy.Wrap(origin.Url("/videos/x/hls1/main/0.ts")));
        request.Headers.Range = new RangeHeaderValue(100_000, null);

        using var response = await Ffmpeg.SendAsync(request);
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal(100_000, response.Content.Headers.ContentRange?.From);
        Assert.Equal(Segment.Length, response.Content.Headers.ContentRange?.Length);
        Assert.Contains("bytes", response.Headers.AcceptRanges);
        Assert.Equal(Segment.AsSpan(100_000).ToArray(), await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("bytes=100000-", Assert.Single(origin.Requests).Range);
    }

    [Fact]
    public async Task AHead_HasTheServersHeaders_AndNoBody()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        using var response = await Ffmpeg.SendAsync(new HttpRequestMessage(HttpMethod.Head, proxy.Wrap(origin.Url("/videos/x/hls1/main/0.ts"))));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Segment.Length, response.Content.Headers.ContentLength);
        Assert.Equal("HEAD", Assert.Single(origin.Requests).Method);
    }

    [Fact]
    public async Task TheServersRefusal_ComesBack()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        using var response = await Ffmpeg.GetAsync(proxy.Wrap(origin.Url("/videos/missing/master.m3u8")));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AServerThatCannotBeReached_IsABadGateway()
    {
        using var proxy = new MpvLoopbackProxy(new HttpClient());
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        int port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();

        using var response = await Ffmpeg.GetAsync(proxy.Wrap($"http://127.0.0.1:{port}/videos/x/master.m3u8"));
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    /// <summary>Any app on the device can reach the loopback address. Without the process's secret,
    /// for an origin it was never given, or with another method, nothing reaches a server.</summary>
    [Theory]
    [InlineData("secret", HttpStatusCode.NotFound)]
    [InlineData("origin", HttpStatusCode.NotFound)]
    [InlineData("method", HttpStatusCode.MethodNotAllowed)]
    public async Task ARequestTheProxyDidNotMake_ReachesNoServer(string wrong, HttpStatusCode expected)
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        using var other = new OriginServer();
        other.Files["/videos/x/master.m3u8"] = ("application/x-mpegURL", Encoding.ASCII.GetBytes(Playlist));
        string wrapped = proxy.Wrap(origin.Url("/videos/x/master.m3u8"));
        var parts = new Uri(wrapped).AbsolutePath.Split('/');   // "", secret, scheme, authority, ...
        string secret = parts[1], authority = parts[3];

        var request = wrong switch
        {
            "secret" => new HttpRequestMessage(HttpMethod.Get, wrapped.Replace(secret, new string('0', secret.Length))),
            "origin" => new HttpRequestMessage(HttpMethod.Get,
                wrapped.Replace(authority, Uri.EscapeDataString(new Uri(other.Url("/")).Authority))),
            _ => new HttpRequestMessage(HttpMethod.Post, wrapped),
        };
        using var response = await Ffmpeg.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(origin.Requests);
        Assert.Empty(other.Requests);
    }

    /// <summary>FFmpeg closing its connection midway (a seek, a stop) ends the request to the server,
    /// rather than leaving it to run to the end of a segment nobody reads.
    ///
    /// <para>The segment never ends on its own: the server makes it as it sends it, so however much
    /// the two loopback connections hold, the server is still sending when FFmpeg lets go, and only
    /// the proxy ending the request stops it. A finite segment could fit whole in socket buffers on
    /// some machine, and a server that had sent its last byte would never see the abort. The wait
    /// is long because only a broken proxy waits it out. With a working proxy it ends at the
    /// server's next write: within a second, even on two busy cores.</para></summary>
    [Fact]
    public async Task FfmpegLettingGoMidway_EndsTheRequestToTheServer()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        origin.Unending.Add("/videos/x/hls1/main/long.ts");

        using (var response = await Ffmpeg.GetAsync(proxy.Wrap(origin.Url("/videos/x/hls1/main/long.ts")),
                   HttpCompletionOption.ResponseHeadersRead))
        {
            await using var body = await response.Content.ReadAsStreamAsync();
            var buffer = new byte[64 * 1024];
            await body.ReadExactlyAsync(buffer);
        }
        Assert.True(origin.Aborted.Wait(TimeSpan.FromSeconds(30)),
            $"the server went on sending: {origin.UnendingSent / 1024} KB and counting");
    }

    /// <summary>FFmpeg letting go while the server has not answered yet (a transcode answers a
    /// request for a segment once it has made it) ends the request to the server too. Nothing the
    /// proxy writes would tell it FFmpeg is gone: it writes only once the server answers.</summary>
    [Fact]
    public async Task FfmpegLettingGoBeforeTheServerAnswers_EndsTheRequestToTheServer()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        origin.Unanswered.Add("/videos/x/hls1/main/7.ts");

        using var letGo = new CancellationTokenSource();
        var get = Ffmpeg.GetAsync(proxy.Wrap(origin.Url("/videos/x/hls1/main/7.ts")),
            HttpCompletionOption.ResponseHeadersRead, letGo.Token);
        Assert.True(origin.Asked.Wait(TimeSpan.FromSeconds(30)), "the request did not reach the server");
        letGo.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => get);
        Assert.True(origin.Aborted.Wait(TimeSpan.FromSeconds(30)), "the server was left with the request");
    }

    /// <summary>FFmpeg letting go while the server pauses midway (a slow connection, a transcode
    /// that is behind) ends the request to the server at once, not when the server sends again.</summary>
    [Fact]
    public async Task FfmpegLettingGoWhileTheServerPauses_EndsTheRequestToTheServer()
    {
        var (origin, proxy) = Start();
        using var _ = origin;
        using var __ = proxy;
        origin.Stalling.Add("/videos/x/hls1/main/8.ts");

        using (var response = await Ffmpeg.GetAsync(proxy.Wrap(origin.Url("/videos/x/hls1/main/8.ts")),
                   HttpCompletionOption.ResponseHeadersRead))
        {
            await using var body = await response.Content.ReadAsStreamAsync();
            await body.ReadExactlyAsync(new byte[OriginServer.StallAfter]);
        }
        Assert.True(origin.Aborted.Wait(TimeSpan.FromSeconds(30)), "the server was left with the request");
    }

    [Theory]
    [InlineData("https://jellyfin.example/videos/x/master.m3u8?api_key=k", true)]
    [InlineData("https://jellyfin.example/videos/x/stream?static=true", false)]
    [InlineData("http://jellyfin.example/videos/x/master.m3u8", false)]
    [InlineData("file:///sdcard/clip.m3u8", false)]
    public void AnHttpsHlsPlaylist_IsCarried_AndNothingElse(string url, bool carried) =>
        Assert.Equal(carried, MpvLoopbackProxy.Carries(url));

    [Fact]
    public void AnHttpsSourceThatIsNotAPlaylist_IsTheStreamsToCarry()
    {
        const string file = "https://jellyfin.example/videos/x/stream?static=true";
        const string playlist = "https://jellyfin.example/videos/x/master.m3u8";
        Assert.True(MpvHttpStream.Carries(file) && !MpvLoopbackProxy.Carries(file));
        Assert.True(!MpvHttpStream.Carries(playlist) && MpvLoopbackProxy.Carries(playlist));
    }

    /// <summary>One request per connection on a raw socket, answered from <see cref="Files"/> or
    /// as one of the path sets says, and every request line recorded.</summary>
    private sealed class OriginServer : IDisposable
    {
        /// <summary>The length an unending body claims, which it never reaches.</summary>
        private const long UnendingLength = 1L << 40;

        private static readonly byte[] Chunk = MakeData(16 * 1024);

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly List<(string Method, string Target, string? Range)> _requests = [];
        private volatile bool _stopped;
        private long _unendingSent;

        public Dictionary<string, (string Type, byte[] Body)> Files { get; } = [];

        /// <summary>Paths whose GET is answered with a body made as it is sent, <see cref="Chunk"/>
        /// over and over: it ends only when a write fails or the server is disposed.</summary>
        public HashSet<string> Unending { get; } = [];

        /// <summary>The bytes of unending bodies sent so far.</summary>
        public long UnendingSent => Interlocked.Read(ref _unendingSent);

        /// <summary>Paths whose request is held unanswered, as a transcode holds a request for a
        /// segment it has not made yet, until the far end goes or the server is disposed.</summary>
        public HashSet<string> Unanswered { get; } = [];

        /// <summary>Paths answered with the head of an unending body and its first
        /// <see cref="StallAfter"/> bytes, and then nothing more until the far end goes or the server
        /// is disposed.</summary>
        public HashSet<string> Stalling { get; } = [];

        public const int StallAfter = 64 * 1024;

        /// <summary>Set when a request has reached the server.</summary>
        public ManualResetEventSlim Asked { get; } = new();

        /// <summary>Set when the far end closed a connection before its answer was all sent.</summary>
        public ManualResetEventSlim Aborted { get; } = new();

        public OriginServer()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public string Url(string pathAndQuery) => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{pathAndQuery}";

        public List<(string Method, string Target, string? Range)> Requests { get { lock (_requests) return [.. _requests]; } }

        private async Task AcceptAsync()
        {
            while (true)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(); }
                catch (Exception e) when (e is SocketException or ObjectDisposedException) { return; }
                _ = Task.Run(() => Serve(client));
            }
        }

        private void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var net = client.GetStream();
                    var reader = new StreamReader(net, Encoding.ASCII, false, 1024, leaveOpen: true);
                    var line = reader.ReadLine()!.Split(' ');
                    string method = line[0], target = line[1];
                    string? range = null;
                    for (string? header = reader.ReadLine(); !string.IsNullOrEmpty(header); header = reader.ReadLine())
                        if (header.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                            range = header["Range:".Length..].Trim();
                    lock (_requests) _requests.Add((method, target, range));
                    Asked.Set();

                    string path = target.Split('?')[0];
                    if (Unanswered.Contains(path))
                    {
                        HoldUntilTheFarEndGoes(client);
                        return;
                    }
                    if (Stalling.Contains(path))
                    {
                        Write(net, $"HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nContent-Length: {UnendingLength}\r\n" +
                                   "Connection: close\r\n\r\n");
                        for (int sent = 0; sent < StallAfter; sent += Chunk.Length)
                            net.Write(Chunk);
                        HoldUntilTheFarEndGoes(client);
                        return;
                    }
                    if (Unending.Contains(path))
                    {
                        Write(net, $"HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nContent-Length: {UnendingLength}\r\n" +
                                   "Connection: close\r\n\r\n");
                        while (!_stopped)
                        {
                            net.Write(Chunk);
                            Interlocked.Add(ref _unendingSent, Chunk.Length);
                        }
                        return;
                    }
                    if (!Files.TryGetValue(path, out var file))
                    {
                        Write(net, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        return;
                    }
                    long from = 0;
                    string head;
                    if (range is not null && range.StartsWith("bytes=", StringComparison.Ordinal))
                    {
                        from = long.Parse(range["bytes=".Length..].TrimEnd('-'));
                        head = $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {from}-{file.Body.Length - 1}/{file.Body.Length}\r\n";
                    }
                    else head = "HTTP/1.1 200 OK\r\n";
                    Write(net, head + $"Content-Type: {file.Type}\r\nContent-Length: {file.Body.Length - from}\r\n" +
                               "Accept-Ranges: bytes\r\nConnection: close\r\n\r\n");
                    if (method == "HEAD") return;
                    for (int at = (int)from; at < file.Body.Length; at += 16 * 1024)
                        net.Write(file.Body, at, Math.Min(16 * 1024, file.Body.Length - at));
                    net.Flush();
                }
                catch (IOException) { Aborted.Set(); }
            }
        }

        /// <summary>Sends nothing until the far end closes the connection, which sets
        /// <see cref="Aborted"/>, or the server is disposed. The far end sends nothing after its
        /// request, so the connection turns readable only when it ends.</summary>
        private void HoldUntilTheFarEndGoes(TcpClient client)
        {
            while (!_stopped)
                if (client.Client.Poll(TimeSpan.FromMilliseconds(20), SelectMode.SelectRead))
                {
                    Aborted.Set();
                    return;
                }
        }

        private static void Write(Stream net, string text)
        {
            net.Write(Encoding.ASCII.GetBytes(text));
            net.Flush();
        }

        public void Dispose()
        {
            _stopped = true;
            _listener.Stop();
        }
    }
}
