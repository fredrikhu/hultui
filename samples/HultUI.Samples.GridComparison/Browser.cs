using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GridComparison;

/// <summary>
/// The web side: the hand-written DOM grids of <c>web/</c> in Microsoft Edge, driven over the
/// DevTools protocol, in the same scenarios and the same harness as HultUI's targets.
/// <list type="bullet">
/// <item><c>--browser</c>: every benchmark measured in headless Edge (<c>web/bench.js</c> runs it in
/// the page; a fresh page each), saved as the same JSON as HultUI's run.</item>
/// <item><c>--browser-shots &lt;dir&gt;</c>: each scenario's grid after one operation, as a PNG.</item>
/// <item><c>--browser-window</c>: <see cref="RealWindow"/>'s contract for the end-to-end run, in an
/// Edge app window; prints the window, the client rectangle and Edge's processes for the
/// orchestrator to measure.</item>
/// </list>
/// Nothing is downloaded: Edge is the one on the machine, with a profile of its own, and the
/// pages come from a small server here, which sends the headers that make the page
/// cross-origin isolated (its clock then reads to 5 µs instead of 100 µs).
/// </summary>
static class Browser
{
    public static string? FindEdge() => new[]
    {
        Environment.GetEnvironmentVariable("GRID_EDGE"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe"),
    }.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));

    private static string WebRoot => Path.Combine(AppContext.BaseDirectory, "web");

    /// <summary>What every Edge here starts with: its own profile, a DevTools port, and none of the
    /// first-run, sync, extension, update and side-panel work of a user's browser.</summary>
    private static List<string> CommonArguments(string profile) =>
    [
        $"--user-data-dir={profile}", "--remote-debugging-port=0", "--no-first-run", "--no-default-browser-check",
        "--disable-extensions", "--disable-component-update", "--disable-background-networking", "--disable-sync",
        "--disable-default-apps", "--disable-features=Translate,msEdgeSidebarV2,msUndersideButton,msEdgeTranslate,EdgeShoppingAssistant",
        "--disable-renderer-backgrounding", "--disable-background-timer-throttling", "--disable-backgrounding-occluded-windows",
    ];

    // ------------------------------------------------------------------------------------------
    // --browser: the timed run.
    // ------------------------------------------------------------------------------------------

    public static int Run(string[] args)
    {
        var o = Options.FromEnvironment();
        string? jsonPath = null;
        string invalidate = "layout", query = "";
        bool pin = true, headed = false;
        for (int i = 1; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
            switch (args[i])
            {
                case "--filter": o = o with { Filter = Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) }; break;
                case "--list": o = o with { List = true }; break;
                case "--iterations": o = o with { Iterations = int.Parse(Next(), CultureInfo.InvariantCulture) }; break;
                case "--warmup": o = o with { Warmup = int.Parse(Next(), CultureInfo.InvariantCulture) }; break;
                case "--min-iteration-ms": o = o with { MinIterationTime = TimeSpan.FromMilliseconds(int.Parse(Next(), CultureInfo.InvariantCulture)) }; break;
                case "--json": jsonPath = Next(); break;
                case "--invalidate": invalidate = Next(); break;
                case "--web-query": query = "&" + Next(); break;
                case "--no-pin": pin = false; break;
                case "--headed": headed = true; break;
                default: Console.Error.WriteLine($"unknown option {args[i]}"); return 2;
            }
        }
        if (FindEdge() is not { } edge) { Console.Error.WriteLine("Microsoft Edge not found (set GRID_EDGE)"); return 2; }

        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; } catch { }
        // Edge's processes inherit the pinning (a child starts with its parent's affinity).
        string? pinning = pin ? PerfSuite.CorePinning.PinToFastestCores() : null;

        using var server = new Server(WebRoot);
        using var edgeRun = EdgeRun.Start(edge, headed
            ? ["--window-size=800,600"]
            : ["--headless=new", "--window-size=800,500", "--hide-scrollbars"],
            // Frames as fast as the page makes them, not at the display's pace: a scenario's
            // thousands of frames take seconds, not minutes. Only the work of each frame is timed.
            ["--disable-frame-rate-limit", "--disable-gpu-vsync", "--js-flags=--expose-gc"]);
        return edgeRun.Page(async page =>
        {
            await page.Navigate($"http://127.0.0.1:{server.Port}/index.html?mode=bench{query}");
            if (!(await page.Evaluate("bench.isolated()")).GetBoolean())
                Console.WriteLine("warning: the page is not cross-origin isolated; its clock reads to 100 µs");
            var names = (await page.Evaluate("bench.list()")).EnumerateArray().Select(e => e.GetString()!)
                .Where(n => o.Filter.Length == 0 || o.Filter.Any(f => n.Contains(f, StringComparison.Ordinal))).ToList();
            if (o.List)
            {
                foreach (var n in names) Console.WriteLine(n);
                return 0;
            }
            edgeRun.RaisePriority();
            var version = await page.Browser("Browser.getVersion");
            Console.WriteLine($"{RuntimeInformation.OSDescription}, {version.GetProperty("product").GetString()}, {(headed ? "a window" : "headless")}");
            if (pinning is not null) Console.WriteLine(pinning);
            Console.WriteLine($"{names.Count} benchmarks, {o.Iterations} iterations after {o.Warmup} of warm-up, "
                + $"at least {o.MinIterationTime.TotalMilliseconds:0} ms an iteration, invalidate_rows = {invalidate}"
                + (query.Length > 0 ? $", page {query[1..]}" : ""));

            var results = new List<Measurement>();
            var clock = Stopwatch.StartNew();
            foreach (var name in names)
            {
                // A fresh page for each benchmark, as HultUI's run makes a session for each.
                await page.Navigate($"http://127.0.0.1:{server.Port}/index.html?mode=bench{query}");
                var options = new JsonObject
                {
                    ["iterations"] = o.Iterations, ["warmup"] = o.Warmup,
                    ["minIterationMs"] = o.MinIterationTime.TotalMilliseconds, ["invalidate"] = invalidate,
                };
                var value = await page.Evaluate($"bench.measure({JsonSerializer.Serialize(name, MeasurementJson.Default.String)}, {options.ToJsonString()})");
                var m = value.Deserialize(MeasurementJson.Default.Measurement)!;
                results.Add(m);
                Console.WriteLine($"{name}: mean {Runner.FormatTime(m.MeanNs)}, median {Runner.FormatTime(m.MedianNs)}, "
                    + $"min {Runner.FormatTime(m.MinNs)}, sd {Runner.FormatTime(m.StdDevNs)} ({m.Invocations} invocations an iteration), "
                    + $"wall {Runner.FormatTime(m.WallMeanNs)}, frames {m.Frames}");
            }
            Console.WriteLine($"measured in {clock.Elapsed.TotalMinutes:0.0} min");
            if (jsonPath is not null)
            {
                File.WriteAllText(jsonPath, JsonSerializer.Serialize(results, MeasurementJson.Default.ListMeasurement));
                Console.WriteLine($"saved {jsonPath}");
            }
            return 0;
        });
    }

    // ------------------------------------------------------------------------------------------
    // --browser-trace <benchmark>: where the page's main thread spends a benchmark's frames.
    // ------------------------------------------------------------------------------------------

    public static int Trace(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("usage: --browser-trace <full benchmark name> [--invalidate layout|none]"); return 2; }
        string name = args[1];
        int at = Array.IndexOf(args, "--invalidate");
        string invalidate = at > 0 && at + 1 < args.Length ? args[at + 1] : "layout";
        int q = Array.IndexOf(args, "--web-query");
        string query = q > 0 && q + 1 < args.Length ? "&" + args[q + 1] : "";
        if (FindEdge() is not { } edge) { Console.Error.WriteLine("Microsoft Edge not found (set GRID_EDGE)"); return 2; }
        PerfSuite.CorePinning.PinToFastestCores();
        using var server = new Server(WebRoot);
        using var edgeRun = EdgeRun.Start(edge, ["--headless=new", "--window-size=800,500", "--hide-scrollbars"],
            ["--disable-frame-rate-limit", "--disable-gpu-vsync", "--js-flags=--expose-gc"]);
        return edgeRun.Page(async page =>
        {
            await page.Navigate($"http://127.0.0.1:{server.Port}/index.html?mode=bench{query}");
            var chunks = new List<JsonElement>();
            var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            page.Connection.Event += (method, p) =>
            {
                if (method == "Tracing.dataCollected") lock (chunks) chunks.Add(p.GetProperty("value"));
                else if (method == "Tracing.tracingComplete") complete.TrySetResult();
            };
            await page.Browser("Tracing.start", new JsonObject
            {
                ["traceConfig"] = new JsonObject { ["includedCategories"] = new JsonArray("devtools.timeline", "blink", "cc", "v8") },
            });
            var m = (await page.Evaluate($"bench.measure({JsonSerializer.Serialize(name, MeasurementJson.Default.String)}, "
                + $"{{iterations: 1, warmup: 0, minIterationMs: 200, invalidate: '{invalidate}'}})")).Deserialize(MeasurementJson.Default.Measurement)!;
            await page.Browser("Tracing.end");
            await complete.Task;

            // The renderer's main thread, and each event's own time (its time less its children's).
            var events = chunks.SelectMany(c => c.EnumerateArray()).ToList();
            var main = events.FirstOrDefault(e => e.GetProperty("ph").GetString() == "M"
                && e.GetProperty("name").GetString() == "thread_name"
                && e.GetProperty("args").GetProperty("name").GetString() == "CrRendererMain");
            int pid = main.GetProperty("pid").GetInt32(), tid = main.GetProperty("tid").GetInt32();
            var spans = events.Where(e => e.GetProperty("ph").GetString() == "X" && e.GetProperty("pid").GetInt32() == pid
                    && e.GetProperty("tid").GetInt32() == tid && e.TryGetProperty("dur", out _))
                .Select(e => (Name: e.GetProperty("name").GetString()!, Ts: e.GetProperty("ts").GetDouble(), Dur: e.GetProperty("dur").GetDouble()))
                .OrderBy(s => s.Ts).ThenByDescending(s => s.Dur).ToList();
            var self = new Dictionary<string, double>();
            var stack = new Stack<(string Name, double End, double Children, double Dur)>();
            void Pop()
            {
                var top = stack.Pop();
                self[top.Name] = self.GetValueOrDefault(top.Name) + top.Dur - top.Children;
                if (stack.Count > 0) { var parent = stack.Pop(); stack.Push(parent with { Children = parent.Children + top.Dur }); }
            }
            foreach (var s in spans)
            {
                while (stack.Count > 0 && stack.Peek().End <= s.Ts) Pop();
                stack.Push((s.Name, s.Ts + s.Dur, 0, s.Dur));
            }
            while (stack.Count > 0) Pop();
            long frames = events.Count(e => e.GetProperty("ph").GetString() == "X" && e.GetProperty("name").GetString() == "FireAnimationFrame"
                && e.GetProperty("pid").GetInt32() == pid);
            double total = self.Values.Sum();
            Console.WriteLine($"{name}: busy {Runner.FormatTime(m.MeanNs)}/op; traced main thread {total / 1000:0} ms over {frames} frames "
                + $"= {total / Math.Max(1, frames):0.0} us a frame (pre-warm and pilot included)");
            foreach (var (n, us) in self.OrderByDescending(kv => kv.Value).Take(18))
                Console.WriteLine($"  {n,-40} {us / Math.Max(1, frames),8:0.0} us a frame  {100 * us / total,5:0.0} %");
            return 0;
        });
    }

    // ------------------------------------------------------------------------------------------
    // --browser-shots <dir>
    // ------------------------------------------------------------------------------------------

    public static int Shots(string directory)
    {
        if (FindEdge() is not { } edge) { Console.Error.WriteLine("Microsoft Edge not found (set GRID_EDGE)"); return 2; }
        Directory.CreateDirectory(directory);
        using var server = new Server(WebRoot);
        using var edgeRun = EdgeRun.Start(edge, ["--headless=new", "--window-size=800,500", "--hide-scrollbars"], []);
        return edgeRun.Page(async page =>
        {
            string url = $"http://127.0.0.1:{server.Port}/index.html?mode=bench";
            var scenarios = new (string Name, string? Layout)[]
            {
                ("create_and_layout_grid", null), ("create_and_first_layout", "Fixed"), ("create_and_first_layout", "Star"),
                ("vertical_small_scrolls", null), ("vertical_row_scrolls", null), ("vertical_jitter_scrolls", null),
                ("forced_stationary_vertical_layouts", null), ("horizontal_small_scrolls", null), ("horizontal_column_scrolls", null),
                ("horizontal_far_column_scrolls", null), ("sort_thousand_rows_with_frame", null), ("collection_insert_remove_burst", null),
                ("collection_move_burst", null), ("detach_reattach", null),
            };
            foreach (var (name, layout) in scenarios)
            {
                foreach (var kind in new[] { "table", "list" })
                {
                    await page.Navigate(url);
                    var r = await page.Evaluate($"bench.shot('{kind}', '{name}', {(layout is null ? "null" : $"'{layout}'")})");
                    string file = $"{(kind == "table" ? "WebTable" : "WebList")}-{name}{(layout is null ? "" : "-" + layout)}.png";
                    await page.Screenshot(Path.Combine(directory, file));
                    Console.WriteLine($"{(kind == "table" ? "WebTable" : "WebList"),-10} {name + (layout is null ? "" : "-" + layout),-36} "
                        + $"{r.GetProperty("did").GetString(),-28} rows on screen {r.GetProperty("rows").GetInt32()}");
                }
            }
            foreach (var kind in new[] { "table", "list" })
            {
                await page.Navigate(url);
                var r = await page.Evaluate($"bench.shotTree('{kind}')");
                string target = kind == "table" ? "WebTable" : "WebList";
                await page.Screenshot(Path.Combine(directory, $"{target}-tree-expanded.png"));
                Console.WriteLine($"{target,-10} {"tree",-36} {"expanded",-28} rows when expanded {r.GetProperty("rows").GetInt32()}");
            }
            return 0;
        });
    }

    // ------------------------------------------------------------------------------------------
    // --browser-window: the real window.
    // ------------------------------------------------------------------------------------------

    public static int Window(string[] args)
    {
        string Arg(string name, string fallback)
        {
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : fallback;
        }
        int Int(string name, int fallback) => int.Parse(Arg(name, fallback.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        string target = Arg("--target", "table");
        int width = Int("--width", Viewport.Width), height = Int("--height", Viewport.Height);
        int x = Int("--x", 80), y = Int("--y", 80);
        if (FindEdge() is not { } edge) { Console.Error.WriteLine("Microsoft Edge not found (set GRID_EDGE)"); return 2; }
        Native.SetProcessDpiAwarenessContext(-4);   // per monitor: rectangles in physical pixels

        using var server = new Server(WebRoot);
        string query = string.Join('&', new[] { "target", "columns", "rows", "step", "warmup", "frames" }
            .Select(k => $"{k}={Uri.EscapeDataString(Arg("--" + k, k switch { "target" => "table", "columns" => "12", "rows" => "10000", "step" => "1", "warmup" => "600", _ => "3000" }))}"));
        var sizes = new System.Collections.Concurrent.BlockingCollection<(int W, int H)>();
        var done = new ManualResetEventSlim();
        server.Mark += text =>
        {
            var parts = text.Split(' ');
            switch (parts[0])
            {
                case "SIZE": sizes.Add((int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture))); break;
                case "START": Console.WriteLine(text); break;
                case "END": Console.WriteLine(text); done.Set(); break;
            }
            Console.Out.Flush();
        };

        string profile = Arg("--profile", Path.Combine(Path.GetTempPath(), "grid-comparison-edge-window"));
        using var edgeRun = EdgeRun.Start(edge,
        [
            $"--app=http://127.0.0.1:{server.Port}/index.html?mode=window&{query}",
            $"--window-position={x},{y}", $"--window-size={width},{height}",
        ], [], profile);

        // The window, placed so that the page's viewport is exactly the size's rectangle.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        IntPtr hwnd = IntPtr.Zero;
        while (hwnd == IntPtr.Zero && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(100);
            hwnd = Native.FindTopWindow(edgeRun.Processes(), "realwindow-web-" + target);
        }
        if (hwnd == IntPtr.Zero) { Console.Error.WriteLine("no Edge window"); return 3; }
        (int W, int H) size = (0, 0);
        string client = "?";
        for (int k = 0; k < 6; k++)
        {
            // The page's first size comes when it has loaded; a later one follows a resize. Only
            // the latest counts, and the warm-up frames run meanwhile: no long waits here.
            if (k == 0) { if (sizes.TryTake(out var first, 10_000)) size = first; }
            else Thread.Sleep(400);
            while (sizes.TryTake(out var s)) size = s;
            var content = Native.ContentRect(hwnd);
            client = $"{size.W}x{size.H}@{content.L}/{content.T}";
            if (size == (width, height) && content.L == x && content.T == y) break;
            Native.GetWindowRect(hwnd, out var outer);
            // The content is where the page draws; the rest of the window (its frame and title) stays around it.
            int left = content.L - outer.L, top = content.T - outer.T;
            int extraW = (outer.R - outer.L) - (content.R - content.L), extraH = (outer.B - outer.T) - (content.B - content.T);
            // HWND_TOPMOST, SWP_NOACTIVATE: above every other window, without taking the keyboard.
            Native.SetWindowPos(hwnd, -1, x - left, y - top, width + extraW, height + extraH, 0x0010);
        }
        var known = new HashSet<int>(edgeRun.Processes());
        Console.WriteLine($"HWND {hwnd.ToInt64()}");
        Console.WriteLine($"CLIENT {client}");
        Console.WriteLine($"PIDS {string.Join(' ', known)}");
        Console.Out.Flush();

        // Edge may start a process during the run (a utility, a spare renderer): each is named
        // when it appears, for the orchestrator to measure too.
        var endBy = DateTime.UtcNow.AddMinutes(5);
        bool ended;
        while (!(ended = done.Wait(500)) && DateTime.UtcNow < endBy)
        {
            var added = edgeRun.Processes().Where(known.Add).ToList();
            if (added.Count > 0)
            {
                Console.WriteLine($"PIDS-ADD {string.Join(' ', added)}");
                Console.Out.Flush();
            }
        }
        Console.WriteLine($"PIDS-END {string.Join(' ', edgeRun.Processes())}");
        Console.Out.Flush();
        return ended ? 0 : 4;
    }

    // ------------------------------------------------------------------------------------------
    // Edge and its page.
    // ------------------------------------------------------------------------------------------

    /// <summary>An Edge of its own (its profile, its processes), closed through the DevTools
    /// protocol when disposed.</summary>
    sealed class EdgeRun : IDisposable
    {
        private readonly Process _process;
        private readonly string _profile;
        private readonly bool _ownsProfile;
        private Cdp? _cdp;

        private EdgeRun(Process process, string profile, bool ownsProfile)
        {
            _process = process;
            _profile = profile;
            _ownsProfile = ownsProfile;
        }

        public static EdgeRun Start(string edge, string[] mode, string[] extra, string? profile = null)
        {
            bool owns = profile is null;
            profile ??= Path.Combine(Path.GetTempPath(), "grid-comparison-edge-" + Environment.ProcessId);
            Directory.CreateDirectory(profile);
            File.Delete(Path.Combine(profile, "DevToolsActivePort"));
            var psi = new ProcessStartInfo(edge) { UseShellExecute = false };
            foreach (var a in CommonArguments(profile).Concat(mode).Concat(extra)) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("about:blank");
            return new EdgeRun(Process.Start(psi)!, profile, owns);
        }

        /// <summary>Edge's processes: the one started and every descendant.</summary>
        public List<int> Processes() => Native.Descendants(_process.Id);

        public void RaisePriority()
        {
            foreach (int id in Processes())
            {
                try { using var p = Process.GetProcessById(id); p.PriorityClass = ProcessPriorityClass.High; } catch { }
            }
        }

        private async Task<Cdp> Connect()
        {
            string file = Path.Combine(_profile, "DevToolsActivePort");
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                try
                {
                    var lines = File.ReadAllLines(file);
                    if (lines.Length >= 2) return _cdp = await Cdp.Connect($"ws://127.0.0.1:{lines[0].Trim()}{lines[1].Trim()}");
                }
                catch (IOException) { }
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Edge did not open its DevTools port");
                await Task.Delay(100);
            }
        }

        /// <summary>Runs <paramref name="work"/> on Edge's first page.</summary>
        public int Page(Func<Page, Task<int>> work) => Task.Run(async () =>
        {
            var cdp = await Connect();
            JsonElement targets = default;
            for (int tries = 0; tries < 50; tries++)
            {
                targets = (await cdp.Send("Target.getTargets")).GetProperty("targetInfos");
                if (targets.EnumerateArray().Any(t => t.GetProperty("type").GetString() == "page")) break;
                await Task.Delay(100);
            }
            string id = targets.EnumerateArray().First(t => t.GetProperty("type").GetString() == "page").GetProperty("targetId").GetString()!;
            string session = (await cdp.Send("Target.attachToTarget", new JsonObject { ["targetId"] = id, ["flatten"] = true }))
                .GetProperty("sessionId").GetString()!;
            var page = new Page(cdp, session);
            await page.Send("Page.enable");
            await page.Send("Runtime.enable");
            await page.Send("Emulation.setDeviceMetricsOverride", new JsonObject
            {
                ["width"] = Viewport.Width, ["height"] = Viewport.Height, ["deviceScaleFactor"] = 1, ["mobile"] = false,
            });
            return await work(page);
        }).GetAwaiter().GetResult();

        public void Dispose()
        {
            try
            {
                var cdp = _cdp ?? Connect().GetAwaiter().GetResult();
                cdp.Send("Browser.close").Wait(TimeSpan.FromSeconds(5));
            }
            catch { }
            if (!_process.WaitForExit(10_000))
                try { _process.Kill(entireProcessTree: true); } catch { }
            _cdp?.Dispose();
            if (_ownsProfile)
            {
                for (int i = 0; i < 10; i++)
                {
                    try { Directory.Delete(_profile, recursive: true); break; } catch { Thread.Sleep(300); }
                }
            }
        }
    }

    /// <summary>A page target over the browser's DevTools connection (flat sessions).</summary>
    sealed class Page(Cdp cdp, string session)
    {
        public Cdp Connection => cdp;

        public Task<JsonElement> Send(string method, JsonObject? parameters = null) => cdp.Send(method, parameters, session);

        public Task<JsonElement> Browser(string method, JsonObject? parameters = null) => cdp.Send(method, parameters);

        public async Task Navigate(string url)
        {
            await Send("Page.navigate", new JsonObject { ["url"] = url });
            for (int i = 0; i < 200; i++)
            {
                try
                {
                    var r = await Send("Runtime.evaluate", new JsonObject
                    {
                        ["expression"] = $"location.href === {JsonSerializer.Serialize(url, MeasurementJson.Default.String)} && document.readyState === 'complete' && typeof bench === 'object'",
                        ["returnByValue"] = true,
                    });
                    if (r.GetProperty("result").TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.True) return;
                }
                catch (CdpException) { }   // the old page went away mid-call
                await Task.Delay(50);
            }
            throw new TimeoutException("the page did not load: " + url);
        }

        public async Task<JsonElement> Evaluate(string expression)
        {
            var r = await Send("Runtime.evaluate", new JsonObject
            {
                ["expression"] = expression, ["awaitPromise"] = true, ["returnByValue"] = true,
            });
            if (r.TryGetProperty("exceptionDetails", out var ex))
                throw new InvalidOperationException($"{expression}: {ex}");
            return r.GetProperty("result").GetProperty("value");
        }

        public async Task Screenshot(string path)
        {
            var r = await Send("Page.captureScreenshot", new JsonObject
            {
                ["format"] = "png",
                ["clip"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["width"] = Viewport.Width, ["height"] = Viewport.Height, ["scale"] = 1 },
            });
            File.WriteAllBytes(path, Convert.FromBase64String(r.GetProperty("data").GetString()!));
        }
    }

    sealed class CdpException(string message) : Exception(message);

    /// <summary>The DevTools protocol over one WebSocket: commands with ids, their replies.</summary>
    sealed class Cdp : IDisposable
    {
        private readonly ClientWebSocket _socket = new();
        private readonly SemaphoreSlim _sending = new(1, 1);
        private readonly Dictionary<int, TaskCompletionSource<JsonElement>> _pending = [];
        private int _next;

        /// <summary>Every event, on the reading thread.</summary>
        public event Action<string, JsonElement>? Event;

        public static async Task<Cdp> Connect(string url)
        {
            var cdp = new Cdp();
            await cdp._socket.ConnectAsync(new Uri(url), CancellationToken.None);
            _ = Task.Run(cdp.Read);
            return cdp;
        }

        public async Task<JsonElement> Send(string method, JsonObject? parameters = null, string? session = null)
        {
            int id = Interlocked.Increment(ref _next);
            var reply = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_pending) _pending[id] = reply;
            var message = new JsonObject { ["id"] = id, ["method"] = method };
            if (parameters is not null) message["params"] = parameters;
            if (session is not null) message["sessionId"] = session;
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
            await _sending.WaitAsync();
            try { await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None); }
            finally { _sending.Release(); }
            return await reply.Task;
        }

        private async Task Read()
        {
            var buffer = new byte[1 << 16];
            var message = new MemoryStream();
            try
            {
                while (_socket.State == WebSocketState.Open)
                {
                    message.SetLength(0);
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await _socket.ReceiveAsync(buffer, CancellationToken.None);
                        if (r.MessageType == WebSocketMessageType.Close) throw new CdpException("DevTools connection closed");
                        message.Write(buffer, 0, r.Count);
                    }
                    while (!r.EndOfMessage);
                    using var doc = JsonDocument.Parse(message.ToArray());
                    var root = doc.RootElement;
                    if (root.TryGetProperty("id", out var idValue))
                    {
                        TaskCompletionSource<JsonElement>? reply;
                        lock (_pending) _pending.Remove(idValue.GetInt32(), out reply);
                        if (root.TryGetProperty("error", out var error)) reply?.TrySetException(new CdpException(error.ToString()));
                        else reply?.TrySetResult(root.GetProperty("result").Clone());
                    }
                    else if (root.TryGetProperty("method", out var method))
                    {
                        if (method.GetString() == "Runtime.exceptionThrown")
                            Console.Error.WriteLine("page: " + root.GetProperty("params").GetProperty("exceptionDetails"));
                        Event?.Invoke(method.GetString()!, root.TryGetProperty("params", out var p) ? p.Clone() : default);
                    }
                }
            }
            catch (Exception e)
            {
                lock (_pending)
                {
                    foreach (var reply in _pending.Values) reply.TrySetException(e is CdpException ? e : new CdpException(e.Message));
                    _pending.Clear();
                }
            }
        }

        public void Dispose() => _socket.Dispose();
    }

    /// <summary>A small HTTP server for the pages (cross-origin isolated) and the page's marks.</summary>
    sealed class Server : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly string _root;
        public int Port { get; }
        public event Action<string>? Mark;

        public Server(string root)
        {
            _root = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(Accept);
        }

        private async Task Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(); }
                catch { return; }
                _ = Task.Run(() => Serve(client));
            }
        }

        private async Task Serve(TcpClient client)
        {
            using var _ = client;
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[64 * 1024];
                int read = 0, headerEnd = -1;
                while (headerEnd < 0)
                {
                    int n = await stream.ReadAsync(buffer.AsMemory(read));
                    if (n == 0) return;
                    read += n;
                    headerEnd = buffer.AsSpan(0, read).IndexOf("\r\n\r\n"u8);
                }
                var lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
                var request = lines[0].Split(' ');
                int length = 0;
                foreach (var line in lines)
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line[15..].Trim(), CultureInfo.InvariantCulture);
                int bodyStart = headerEnd + 4;
                while (read - bodyStart < length)
                {
                    int n = await stream.ReadAsync(buffer.AsMemory(read));
                    if (n == 0) break;
                    read += n;
                }
                if (request[0] == "POST" && request[1].StartsWith("/mark", StringComparison.Ordinal))
                {
                    Mark?.Invoke(Encoding.UTF8.GetString(buffer, bodyStart, Math.Min(length, read - bodyStart)));
                    await Respond(stream, "204 No Content", "text/plain", []);
                    return;
                }
                string file = request[1].Split('?')[0].TrimStart('/');
                if (file.Length == 0) file = "index.html";
                string full = Path.GetFullPath(Path.Combine(_root, file));
                if (!full.StartsWith(_root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                {
                    await Respond(stream, "404 Not Found", "text/plain", "not found"u8.ToArray());
                    return;
                }
                string type = Path.GetExtension(full) switch
                {
                    ".html" => "text/html; charset=utf-8",
                    ".js" => "text/javascript; charset=utf-8",
                    _ => "application/octet-stream",
                };
                await Respond(stream, "200 OK", type, await File.ReadAllBytesAsync(full));
            }
            catch (IOException) { }
        }

        private static async Task Respond(NetworkStream stream, string status, string type, byte[] body)
        {
            string head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\n"
                + "Cross-Origin-Opener-Policy: same-origin\r\nCross-Origin-Embedder-Policy: require-corp\r\n"
                + "Cross-Origin-Resource-Policy: same-origin\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
            await stream.WriteAsync(body);
        }

        public void Dispose() => _listener.Stop();
    }

    /// <summary>Windows: processes, windows, rectangles.</summary>
    static partial class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        public static bool SetProcessDpiAwarenessContext(int context) => SetProcessDpiAwarenessContext((IntPtr)context);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        public static void SetWindowPos(IntPtr hwnd, int after, int x, int y, int w, int h, uint flags) => SetWindowPos(hwnd, (IntPtr)after, x, y, w, h, flags);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        private delegate bool EnumProc(IntPtr hwnd, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc f, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);

        public static List<int> Descendants(int root)
        {
            var children = new Dictionary<uint, List<uint>>();
            IntPtr snapshot = CreateToolhelp32Snapshot(0x2, 0);
            try
            {
                var e = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
                for (bool ok = Process32FirstW(snapshot, ref e); ok; ok = Process32NextW(snapshot, ref e))
                {
                    if (!children.TryGetValue(e.th32ParentProcessID, out var list)) children[e.th32ParentProcessID] = list = [];
                    list.Add(e.th32ProcessID);
                }
            }
            finally { CloseHandle(snapshot); }
            var result = new List<int> { root };
            for (int i = 0; i < result.Count; i++)
                if (children.TryGetValue((uint)result[i], out var list))
                    foreach (var c in list) if (c != 0 && !result.Contains((int)c)) result.Add((int)c);
            return result;
        }

        public static IntPtr FindTopWindow(List<int> processes, string titlePrefix)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (!processes.Contains((int)pid) || !IsWindowVisible(h)) return true;
                var sb = new StringBuilder(256);
                GetWindowText(h, sb, 256);
                if (!sb.ToString().StartsWith(titlePrefix, StringComparison.Ordinal)) return true;
                found = h;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>The screen rectangle the page draws in: Chromium's content child window, or the
        /// client area when there is none.</summary>
        public static RECT ContentRect(IntPtr top)
        {
            IntPtr content = IntPtr.Zero;
            EnumChildWindows(top, (h, _) =>
            {
                var sb = new StringBuilder(128);
                GetClassName(h, sb, 128);
                if (sb.ToString() != "Chrome_RenderWidgetHostHWND") return true;
                content = h;
                return false;
            }, IntPtr.Zero);
            if (content != IntPtr.Zero && GetWindowRect(content, out var r)) return r;
            GetClientRect(top, out var c);
            var p = new POINT();
            ClientToScreen(top, ref p);
            return new RECT { L = p.X, T = p.Y, R = p.X + c.R, B = p.Y + c.B };
        }
    }
}
