using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Meridian.Tests.Fixtures;
using Xunit;

namespace Meridian.Tests;

/// <summary>
/// The window crossing the breakpoint (<see cref="MeridianApp.ForceBottomWindowWidth"/>) with a field
/// focused: the response pane moves under the editor or back beside it, and the field keeps the
/// keyboard, its caret and its selection, so the next key lands in it. The editor's container was
/// keyed by the pane's place, so every crossing made the editor again: the focus went to nothing and
/// the next key was lost (plan 17 round 22, suite scenario j). The pane itself is one part per place,
/// and its controls take the keyboard back where it goes.
/// </summary>
public class BreakpointFocusTests : IClassFixture<TestHttpServer>, IDisposable
{
    private const int Wide = 1400, Narrow = 1200, Height = 800;

    private readonly string _root = Directory.CreateTempSubdirectory("meridian-breakpoint-focus-").FullName;

    public BreakpointFocusTests(TestHttpServer server)
    {
        Write("orders/create.req",
            $"POST {server.Origin}/two\nname Create an order\nheader Accept: application/json\nheader X-Trace: abc-123\n"
            + "body json\n{\n  \"customer\": \"c-42\",\n  \"lines\": [1, 2, 3]\n}\nend\n");
        Write("envs/local.env", "base_url=http://localhost:8080\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void Hosted(Action<HeadlessSession, MeridianApp> body)
    {
        using var session = HeadlessSession.Create(Wide, Height);
        MeridianApp? app = null;
        try
        {
            app = new MeridianApp(session.Application, session.Window.Window);
            session.Application.SetRoot(app.Mount());
            app.OpenWorkspace(_root);
            session.PumpFrame();
            Assert.True(Narrow < app.ForceBottomWindowWidth && Wide >= app.ForceBottomWindowWidth,
                $"{Narrow} and {Wide} do not straddle the breakpoint at {app.ForceBottomWindowWidth:0.#}");
            Click(session, "req-create");
            body(session, app);
        }
        finally
        {
            app?.Dispose();
        }
    }

    private static void Click(HeadlessSession session, string automationId)
    {
        (session.Window.FindByAutomationId(automationId)
            ?? throw new Xunit.Sdk.XunitException($"#{automationId} not found")).Click();
        session.PumpFrames(2);
    }

    private static void Resize(HeadlessSession session, MeridianApp app, int width)
    {
        session.Window.SetClientSize(width, Height);
        session.PumpFrames(3);
        Assert.Equal(width < Wide, app.ResponseAtBottom);
        Assert.NotNull(session.Window.FindByAutomationId(width < Wide ? "response-bottom" : "response-right"));
    }

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static (string Text, int Start, int End, int Caret) Field(Element? e) => e switch
    {
        TextAreaElement a => (a.Text, a.SelectionStart, a.SelectionEnd, a.CursorPosition),
        TextInputElement i => (i.Text, i.SelectionStart, i.SelectionEnd, i.CursorPosition),
        _ => throw new Xunit.Sdk.XunitException($"{e?.GetType().Name ?? "nothing"} has the keyboard, not a field"),
    };

    private static void Select(Element e, int anchor, int caret)
    {
        if (e is TextAreaElement a) a.Select(anchor, caret);
        else ((TextInputElement)e).Select(anchor, caret);
    }

    /// <summary>The body, the URL field and a header value: each is the element it was after every
    /// crossing, both ways, with the keyboard, the text typed into it, its caret and its selection,
    /// and the next key replaces the selection.</summary>
    [Theory]
    [InlineData("subtab-body", "body-editor")]
    [InlineData("url-display", "url-input")]
    [InlineData("subtab-headers", "header-value-0")]
    public void A_field_in_the_editor_keeps_the_keyboard_and_its_selection_across_the_breakpoint(string open, string field)
    {
        Hosted((session, app) =>
        {
            Click(session, open);
            if (field != "url-input") Click(session, field);
            var element = Focused(session);
            Assert.Equal(field, element?.AutomationId);
            session.Window.TypeText("typed");
            session.PumpFrames(2);

            foreach (int width in new[] { Narrow, Wide, Narrow, Wide })
            {
                Select(element!, 2, 6);
                string before = Field(element).Text;

                Resize(session, app, width);
                Assert.Same(element, Focused(session));
                Assert.True(session.Window.Window.IsInTree(element!), $"#{field} left the window at {width}");
                var (text, start, end, caret) = Field(element);
                Assert.Equal((before, 2, 6, 6), (text, start, end, caret));

                session.Window.TypeText("k");
                session.PumpFrames(2);
                Assert.Same(element, Focused(session));
                Assert.Equal(before[..2] + "k" + before[6..], Field(element).Text);
            }

            // The user's flip (Ctrl+\) moves the pane the same way, and keeps the field too.
            foreach (bool bottom in new[] { true, false })
            {
                Select(element!, 1, 3);
                session.Window.PressKey(KeyCode.Backslash, KeyModifiers.Ctrl);
                session.PumpFrames(2);
                Assert.Equal(bottom, app.ResponseAtBottom);
                Assert.Same(element, Focused(session));
                var (_, start, end, caret) = Field(element);
                Assert.Equal((1, 3, 3), (start, end, caret));
            }
        });
    }

    /// <summary>The response pane is one part per place: where it goes, the same control has the
    /// keyboard, the body with its selection and the find field with its query and selection, and
    /// the next key types into the query.</summary>
    [Fact]
    public void The_response_body_and_the_find_field_take_the_keyboard_back_where_the_pane_goes()
    {
        Hosted((session, app) =>
        {
            Click(session, "send");
            session.PumpUntil(() => session.Window.FindByAutomationId("response-body") is not null, TimeSpan.FromSeconds(10));
            session.PumpFrames(3);

            var body = session.Window.FindByAutomationId("response-body")!.Element;
            body.Focus();
            Select(body, 3, 9);
            session.PumpFrames(1);
            foreach (int width in new[] { Narrow, Wide })
            {
                Resize(session, app, width);
                var now = Focused(session);
                Assert.Equal("response-body", now?.AutomationId);
                Assert.NotSame(body, now);   // the other place's pane
                var (_, start, end, caret) = Field(now);
                Assert.Equal((3, 9, 9), (start, end, caret));
                body = now!;
            }

            session.Window.Window.ClearFocus();
            session.PumpFrames(1);
            session.Window.PressKey(KeyCode.F, KeyModifiers.Ctrl);
            session.PumpFrames(3);
            Assert.Equal("find-input", Focused(session)?.AutomationId);
            session.Window.TypeText("yankee");
            session.PumpFrames(2);
            foreach (int width in new[] { Narrow, Wide })
            {
                Select(Focused(session)!, 1, 4);
                Resize(session, app, width);
                var now = Focused(session);
                Assert.Equal("find-input", now?.AutomationId);
                Assert.Equal(("yankee", 1, 4, 4), Field(now));
            }
            session.Window.TypeText("y");
            session.PumpFrames(2);
            Assert.Equal("yyee", Field(Focused(session)).Text);

            // The pane's own flip button, pressed from the keyboard: the button where the pane went
            // has the keyboard, so a second press flips it back.
            var flip = session.Window.FindByAutomationId("flip-pane")!.Element;
            flip.Focus();
            session.PumpFrames(1);
            foreach (bool bottom in new[] { true, false })
            {
                session.Window.PressKey(KeyCode.Enter);
                session.PumpFrames(2);
                Assert.Equal(bottom, app.ResponseAtBottom);
                Assert.Equal("flip-pane", Focused(session)?.AutomationId);
            }
        });
    }
}
