# Web Views

How to put a web page in a HultUI app. The design and the reasons behind it are in
[design/WEBVIEW.md](design/WEBVIEW.md); this page is the consumer's view.

```csharp
using HultUI.WebView;           // WebViewController, WebViewElement, WebViewOptions, IWebEngine
using HultUI.WebView.WebView2;  // WebView2Engine (Windows)
using HultUI.WebView.Testing;   // FakeWebEngine (ships inside HultUI.WebView)
```

## Packages

| Package | What it is |
|---|---|
| `HultUI.WebView` | The engine contract, the reactive `WebViewController`, `WebViewElement`, and `FakeWebEngine` for tests. **No browser.** |
| `HultUI.WebView.WebView2` | The Windows engine: Microsoft Edge WebView2. Brings `WebView2Loader.dll`; the WebView2 Runtime itself is the user's — Windows 11 ships it, and `Availability` says when it is missing. |
| `HultUI.WebView.Cef` | The Linux engine: CEF (Chromium), from the distribution's package on Fedora (`sudo dnf install cef`; CEF 146 or later) and on Debian and Ubuntu from `HultUI.WebView.Cef.Natives.linux-x64` (or `.linux-arm64`), a package of CEF's official build that lands in `cef/` beside the application (run on Debian 13 and Ubuntu 24.04; arm64 not yet). Brings `hultui-cef-helper`, the small executable CEF starts its own processes from. **Being built:** pages, script, messages, input, focus, the input method, navigation and its policy, context menus, dialogs, downloads, permissions and drags work, on Wayland a page's frames stay on the GPU, and a page is read by screen readers through AT-SPI. |

An app that never shows a web page references none of these and pays nothing.

## The shape

```csharp
[STAThread]                                           // WebView2 refuses any other apartment
static void Main()
{
    using var app = new Application("Help", 1000, 700);
    using var engine = new WebView2Engine();          // one per app: it owns the browser process
    if (!engine.Availability.IsAvailable)
        Console.Error.WriteLine(engine.Availability.Reason);   // + InstallLink, when there is one

    using var web = new WebViewController(engine);    // one per page
    web.Navigate(new Uri("https://example.org"));      // held until the engine is ready

    app.SetRoot(Flex.Column().Children(
        Toolbar(web),
        WebViewElement.New(web).FlexGrow(1)));         // has no size of its own: give it one
    app.Run();
}
```

`WebViewController` is signal-backed: `State`, `Error`, `Source`, `Title`, `IsLoading`,
`CanGoBack` and `CanGoForward` are tracked when read inside a `Build()`. **State is the
engine's word**: `Navigate` does not set `Source`; the engine does when the navigation
commits. Commands — `Navigate`, `NavigateToString`, `GoBack`, `GoForward`, `Reload`,
`Stop`, `ExecuteScriptAsync`, `PostMessage` — run on the UI thread.

Some engines are not ready until the page is placed in a window (WebView2 needs one to
create itself under), so a controller whose element has never been drawn stays
`Initializing`. Commands and scripts issued before then are held and sent in order.

## What the app is asked

```csharp
web.NavigationStarting += request =>                  // UI thread; cancel inside the handler
{
    if (request.Uri.Host != "docs.example.org") request.Cancel();
};
web.NewWindowRequested += request =>                  // target=_blank, window.open: already refused
    OpenInSystemBrowser(request.Uri);                  // or web.Navigate(request.Uri)
web.MessageReceived += message =>                     // window.chrome.webview.postMessage(...)
    Handle(message.Json, message.Origin);             // null origin: a NavigateToString document
```

Messages are JSON both ways: `PostMessage(json)` reaches the page's
`chrome.webview.addEventListener('message', e => …)` with `e.data` parsed. Only origins in
`WebViewOptions.MessageOrigins` reach `MessageReceived` — by default just
`WebViewOptions.AppOrigin` (`https://app.example`) and string documents — so a page from
the internet cannot talk to the app unless it is listed. `["*"]` accepts any origin.

## Local content

`ContentFolder` serves a folder at `WebViewOptions.AppOrigin`, `https://app.example/`:

```csharp
var web = new WebViewController(engine, new WebViewOptions
{
    ContentFolder = Path.Combine(AppContext.BaseDirectory, "web"),
});
web.Navigate(WebViewOptions.AppOrigin + "/index.html");
```

The page finds its stylesheets, scripts, images and data by relative paths, as on a web
server, and its messages reach the app without listing anything, since `AppOrigin` is in
`MessageOrigins` by default. The folder must exist when the controller is created; a
relative path is taken from the working directory then. Pages from other origins may use its
files as an image or script source but cannot read them with `fetch`.

The origin is `app.example` rather than something under `.local`: that name space belongs to
local-network discovery, and WebView2 waited two seconds for a lookup on every navigation
to it.

Both engines serve it the same way. A path that leaves the folder is refused, on Linux a
symbolic link pointing out of it too. A missing file fails as a navigation (a 404 on Linux),
and so does the folder's own address, `https://app.example/`: neither engine serves an index
file, so name the file (WebView2 reports the folder's address as `ConnectionAborted`, with no
HTTP status). Files are typed by extension (the web's usual
ones; anything else is `application/octet-stream`), and a byte range is answered, so a video
can seek. Each page serves its own folder: two pages with different folders see different
files at the same address. On Linux a service worker's requests, which come from no page, are
served the folder when every page that has one has the same.

Without Chromium's sandbox (below), the folder is the application's own content and loads, its
files included; its pages get the same stricter `Content-Security-Policy` as string pages.

## The page's menus, dialogs, downloads and permissions

The engine's own interface for these never shows. Each reaches the controller as a request
that is answered exactly once — the page, or the engine, waits for the answer — and each has
a default that needs nothing from the app:

| Request | Default | The app can |
|---|---|---|
| `ContextMenuRequested` | A HultUI context menu where the page asked, with the page's editing and copying entries (cut, copy, paste, select all, copy link, spelling) and none of a browser's (back, reload, save as, print) | Change `request.Items` — remove, reorder, add its own `new WebContextMenuItem("Open in browser", action)`, pick from `request.EngineItems` — or set `Handled` and answer with `Select`/`Dismiss` itself |
| `ScriptDialogRequested` | `alert`, `confirm`, `prompt` and the leave-page question as a HultUI dialog that says whose page is asking; Enter answers yes, Escape no | `Accept(text)` or `Cancel()` in the handler, or set `Handled` and answer later |
| `DownloadRequested` | **Cancelled** | `SaveTo(path)`, or `Defer()` and call `SaveTo` after a save dialog; `request.Download` reports progress |
| `PermissionRequested` | **Denied** — camera, microphone, location, notifications, clipboard reading, everything | `Allow()`, or `Defer()` and answer after asking the person |

```csharp
web.ContextMenuRequested += menu =>
{
    if (menu.Target.LinkUri is { } link)
        menu.Items.Add(new WebContextMenuItem("Open in browser", () => OpenInSystemBrowser(link)));
};
web.DownloadRequested += download =>
{
    download.Defer();                                   // the answer comes after a dialog
    window.FileDialogs.SaveFileAsync(download.SuggestedFileName).ContinueWith(t =>
        Application.InvokeOnMainThread(() =>            // answers go back on the UI thread
        {
            if (t.Result is { } path) download.SaveTo(path).Changed += ShowProgress;
            else download.Cancel();
        }));
};
web.PermissionRequested += p =>
{
    if (p.Permission == WebPermission.ClipboardRead && p.Origin?.Host == "docs.example.org") p.Allow();
};
```

While the page's menu or dialog is open the keyboard is HultUI's — arrows, Enter and Escape
work the menu, typing goes into a prompt — and it goes back to the page when it closes. The
sample saves downloads through a save dialog and shows their progress in its status line.

The dialogs' own words ("Leave this page?", "example.com says") are in the app's
[language](LOCALIZATION.md), from `WebViewStrings`. The page menu's entries are the engine's, in the
language of the user's system. Choose among them by `Name`, never by `Label`.

## Options

```csharp
new WebViewController(engine, new WebViewOptions
{
    UserDataFolder = Path.Combine(appData, "WebView"),  // cookies, cache; default is per user, per app
    ContentFolder = Path.Combine(AppContext.BaseDirectory, "web"),  // served at https://app.example/
    DevTools = true,                                     // F12 / context menu; off by default
    UserAgent = "MyApp/1.0",
    MessageOrigins = ["https://docs.example.org"],
});
```

## What behaves like any element

The page is drawn by HultUI, not laid over it by the operating system: it clips, scrolls
and sits under dropdowns, menus, tooltips and dialogs like anything else. It is focusable;
Tab into it lands on the page's first field and Shift+Tab on its last, and tabbing out of
the page moves on to the next element. Its accessible name is the page's title unless the
app sets one. Unmounting the element hides the page without reloading it: a tab switch
keeps the page as it was.

**A hidden page keeps its browser, and gives back its frames' GPU memory.** On Windows, in the
first frame after the element goes, the page gives back what its frames go through: the
capture's interop texture and its GL registration, and on Vulkan the image the renderer lent it.
Shown again, WebView2 sends the page's frame and it is drawn through them made anew, 11–28 ms
after the element is added (What it costs has the memory). The browser's processes stay until the controller is disposed —
six `msedgewebview2` of about 300 MB together, for one page — so an app that keeps a page the
user may not come back to can dispose its controller after a while and make a new one when it is
wanted, at about a third of a second to the new page's first frame. Meridian does after a minute.

**One element per controller.** The element tells the engine where the page is; two
elements showing one controller would fight over it.

## Screen readers

The page's own accessibility tree — the browser's, with its headings, links and fields — is
part of the window's: it hangs under the web view element, where a reader walking the
app's tree comes to it. The element itself is a group named after the page's title (or
whatever the app set as `AccessibleName`), with the rectangle it has on screen. A point
over the page resolves to the page's element under it, not to the group, and focus inside
the page is reported as the focused field or button. None of it needs anything from the
app.

Between the element and the page's document a reader passes the embedded browser's own
containers, as in any WebView2 application; they are unnamed panes and the control view
skips most of them. The tree arrives a moment after the page does — the engine waits for
the browser to make its windows — and until then the element is an empty group.

Give the element an `AutomationId` if UI tests need to find the page's place in the tree.

## Keys while the page has focus

Typing goes to the page — on Windows through WebView2's own focus window, so input methods
work as in Edge. Shortcuts are offered to the app first: a key with Ctrl or Alt held, or a
function key, is dispatched as a `KeyDownEvent` from the web view element up through its
ancestors, so an app's `OnKeyDown` on the root sees Ctrl+L or F11 as usual. A handler that
sets `StopPropagation` takes the key, and the page never sees it; otherwise the page gets it
too. Typing, arrows, Tab and Escape are the page's alone.

## Developer tools

Off by default, because a page from the internet should not hand anyone its inner workings by
accident. With `DevTools = true`, the engine's own developer tools open in a native window of
their own, three ways:

- **F12** in the page. It is a function key, so the app is offered it first (above); a handler
  that takes it keeps it from the page and from the tools.
- **Inspect** on the page's context menu, at the element under the pointer.
- **From code**: `web.OpenDevTools()`, for a menu item or a button. It waits for the engine if
  it is not ready, throws `InvalidOperationException` when the options leave developer tools
  off, and `NotSupportedException` on an engine without `WebEngineCapabilities.DevTools`.

On Windows these are WebView2's own (Edge's) developer tools. The tools are not drawn by
HultUI: they are a window like any other application's, on the desktop, not in the app's
window. The sample's `--devtools` switch turns them on and adds a toolbar button.

On Linux these are CEF's (Chromium's) developer tools, in a native top-level window of their
own on the desktop, on Wayland and on X11 alike: a Wayland window when the app runs on Wayland,
an X11 one under X11 (the engine starts CEF on the window's own platform). F12 and
Ctrl+Shift+I open them, as in a browser; **Inspect** opens them at the element under the
pointer. A second call shows the window already open, and the tools close with their page.

## Running without the sandbox (Linux)

Chromium's sandbox keeps a page that exploits a browser bug away from the rest of the system.
On Linux it cannot start as root, on Ubuntu 23.10 and later without the AppArmor profile the
application's package installs, or where user namespaces are turned off; there the engine reports
itself unavailable, with the reason (`web.Error`, or `CefEngine.Availability` before any page).
An application that shows only its own content may run there without the sandbox instead:

```csharp
var engine = new CefEngine(new CefEngineOptions { Sandbox = false });
```

**Without the sandbox, a page that exploits a browser bug runs with the user's full rights.** So
the engine then loads only the application's own content: the pages it gives as strings
(`NavigateToString`), `WebViewOptions.AppOrigin` (`https://app.example`, which `ContentFolder` serves),
and `data:`, `blob:` and `about:blank`. Every other request, in every frame and of every kind
(documents, frames, scripts, styles, images, `fetch`, a worker's requests, a service worker's
included), is refused and logged once on standard error. A navigation elsewhere completes as
failed, with `Error` "BlockedWithoutSandbox". The pages the engine serves itself also come with
a stricter `Content-Security-Policy` (`default-src 'self' 'unsafe-inline' 'unsafe-eval' data:
blob:`), so they refuse an outside connection before it is a request; it is what stops a
WebSocket, which no request filter of CEF's sees. A `data:` document the application navigates
to itself has no such policy: show untrusted HTML with `NavigateToString`. WebRTC may not use
UDP except through a proxy, for the whole process, so a peer connection finds no route.
`AllowUntrustedContentWithoutSandbox = true` lifts the limits on content (not WebRTC's), for an
application that knowingly shows untrusted content without a sandbox; it is ignored while the
sandbox is on.

CEF runs once per process, in one mode: the engine whose page starts it decides. A later engine
asking for the other mode is unavailable, and its pages fail (`InitializationFailed`), saying why.
`CefEngine.IsSandboxed` tells, once CEF has started, how it actually runs, and CEF says so on
standard error when it starts without the sandbox. The diagnostic
`HULTUI_CEF_SWITCHES=no-sandbox` turns the sandbox off the same way, enforcement included. On
Windows there is nothing of this: WebView2's sandbox always starts.

## What it costs

A still page costs nothing: frames come only when the page changes. A page that animates
every frame is carried on the GPU from the browser to the screen on both renderers — the
capture's D3D11 texture is read by GL in place and blitted into the frame the renderer
composites — and costs this process roughly 60–100 ms of CPU a second on the GL renderer
and 20–90 on Vulkan, at 1650×1072 and 60 frames a second, most of it HultUI redrawing
the window. That was weighed against giving the page a surface of its own, and kept
([DECISIONS.md](DECISIONS.md), "Animating pages and video").
Several pages, and videos beside them, can share a window on either renderer:
on Vulkan each is lent a shared image of its own. Where the driver lacks the
interop the frame is read back and uploaded instead, at about 220 ms/s;
`HULTUI_WEBVIEW2_INTEROP=0` forces that, for a driver that mishandles the interop.

A page's GPU memory, a still page of 2160×779 px on an RTX 4080 (this process, DXGI): with the
page shown 87 MB on GL and 134–141 on Vulkan; hidden 72 and 97; with its controller disposed 42
and 66, against 27 and 46 with no page at all. Shown again, the page's frame arrives 11–28 ms
after the element is added; a new page's first frame, 0.25–0.35 s after its document goes in.

## When the graphics driver restarts

The page is not loaded again: it keeps its state, its form fields and its place, and its picture comes back with the window's
([THREADING.md](THREADING.md#when-the-graphics-driver-restarts)). The engines restart their own GPU processes. What
the page itself draws with WebGL or WebGPU is the page's to make again (`webglcontextlost`), as in a browser.

## Limits, for now

- Drag and drop needs `[STAThread]` on Windows: files and text dropped from outside reach the
  page, drags inside the page work, and a page's drag can be dropped on another application.
  A page learns of a drag about a quarter of a second after it enters (Edge is quicker: its
  drop target is in the browser's own process). On Linux, files and text dropped from
  outside reach the page, and drags inside the page work, but **a page's drag cannot be
  dropped on another application**; and as SDL names a drag's files only at the drop, a
  page's drop zone learns what is coming only then (it can still take the drop).
- On Linux, **one profile per process**. CEF keeps cookies, storage and cache in one folder
  per process, and the first page's `UserDataFolder` decides which (the application's
  default, `~/.local/share/<app>/CEF`, when it names none). A later page may name that folder,
  name none, or name a folder inside it, which gets a session of its own; a page naming any
  other folder fails (`WebViewState.Failed`, with a message saying which folder is in use).
  WebView2 has no such rule: there each folder is its own browser.
- On Linux, **a second instance of an application runs on a temporary profile.** Chromium
  allows one browser per profile, so the second copy of an application cannot share the
  first's: its pages work, but without the first's cookies and storage, and what it stores is
  deleted when it exits. On Windows, instances share their user data folder's browser.
- On Linux, **pages are asked only for the camera and microphone.** CEF's off-screen pages
  have no permission prompts: notifications, location, the clipboard, MIDI, window placement
  and the rest are denied without `PermissionRequested`. The camera and microphone are asked
  one request per device, and given only if all asked are allowed.
- On Linux, a context menu's `Target.LinkText` is always null (CEF does not give it).
- On Linux, **a page's accessibility tree is the main frame's**: an iframe's content is not
  in it. And a node's position does not follow scrolling inside a scrolled part of the page
  (the page's own scrolling it follows). The tree is kept only while assistive technology is
  on (`org.a11y.Status`), so a screen reader started after the app sees the page a moment
  after it asks.
- On Ubuntu 23.10 and later, **an application with a bundled CEF needs an AppArmor profile**,
  which its `.deb` installs (`HultUI.WebView.Cef.Natives`' README has the profile, the
  maintainer scripts and the `Depends` line). Without one the engine reports itself unavailable,
  with the reason. Such an application ships as its own executable, not `dotnet app.dll`.
- On Linux without a GPU (a virtual machine) pages are pixels, drawn in software.
- On Linux, **pages under X11 take the pixel path**: GPU zero-copy needs HultUI's window on
  Wayland (EGL; under X11 HultUI's GL context is GLX, which cannot take CEF's buffers). On
  Wayland an animating page costs this process about 95–120 ms/s of CPU at 1656×968 and 60
  frames a second, against 170–240 on the pixel path; `HULTUI_CEF_ZERO_COPY=0` turns it off.
- The CEF engine is being built (above); `FakeWebEngine` runs anywhere.

## Testing

`FakeWebEngine` is a scripted engine with no browser: pages are solid colours with
titles, navigation has a real history, and every command, pointer event and key it was
sent is recorded on its view. Like WebView2, it becomes ready at the first placement in a
window, so under a headless session pump a couple of frames after setting the root.

```csharp
using var session = HeadlessSession.Create(800, 600);
var engine = new FakeWebEngine();
engine.Pages[new Uri("https://a.test/")] = new FakePage("Docs", Color.White);
using var web = new WebViewController(engine);
session.Application.SetRoot(Flex.Column().Children(WebViewElement.New(web).FlexGrow(1)));
session.PumpFrames(2);                                // draw, then deliver the placement

web.Navigate(new Uri("https://a.test/"));
Assert.Equal("Docs", web.Title);
engine.Views[0].RaiseMessage("{\"clicked\":1}", origin: null);   // what the page would do
```
