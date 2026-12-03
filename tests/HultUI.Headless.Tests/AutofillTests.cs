using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// What a window tells a platform's autofill (Android's, for a password manager:
/// docs/design/AUTOFILL.md) as the focus moves through a sign-in form, and how a fill comes back:
/// the form's fields with their kinds and places, focus in and out, values typed, the form gone,
/// and the fields filled as a paste would fill them.
/// </summary>
public sealed class AutofillTests : IDisposable
{
    private readonly Recorder _platform = new();

    public AutofillTests() => Window.AutofillPlatform = _platform;

    public void Dispose() => Window.AutofillPlatform = null;

    private sealed class Recorder : IAutofillPlatform
    {
        public readonly List<string> Calls = [];
        public IReadOnlyList<AutofillField> Form = [];

        public void Entered(Window window, IReadOnlyList<AutofillField> form, int focused)
        {
            Form = form;
            Calls.Add($"entered {focused}");
        }

        public void Exited(Window window, int id) => Calls.Add($"exited {id}");

        public void ValueChanged(Window window, int id, string value) => Calls.Add($"value {id} {value}");

        public AutofillField Place;

        public void Moved(Window window, AutofillField field)
        {
            Place = field;
            Calls.Add($"moved {field.Id}");
        }

        public void Gone(Window window) => Calls.Add("gone");
    }

    private sealed record Page(TextInputElement Server, TextInputElement User, TextInputElement Password);

    /// <summary>Aperture's sign-in, as its fields are made: a server address, a username and a
    /// masked password, each named, and a button.</summary>
    private static Page SignIn(HeadlessSession session)
    {
        var server = TextInput.New("");
        server.InputKind = TextInputKind.Url;
        server.Placeholder = "jellyfin.home";
        var user = TextInput.New("");
        user.InputKind = TextInputKind.Username;
        user.AccessibleName = "Username";
        var password = TextInput.New("");
        password.Masked = true;
        password.AccessibleName = "Password";
        session.Application.SetRoot(Box.New().Padding(10f).Children(server, user, password, Button.New("Connect")));
        session.PumpFrames(2);
        return new Page(server, user, password);
    }

    [Fact]
    public void FocusInAFieldShowsTheFormAroundIt()
    {
        using var session = HeadlessSession.Create(300, 220, scale: 2f);
        var page = SignIn(session);

        page.User.Focus();
        session.PumpFrames(1);

        var form = _platform.Form;
        Assert.Equal([TextInputKind.Url, TextInputKind.Username, TextInputKind.Password], form.Select(f => f.Kind));
        Assert.Equal($"entered {form[1].Id}", Assert.Single(_platform.Calls));
        Assert.Equal("jellyfin.home", form[0].Placeholder);
        Assert.Equal("Username", form[1].Name);
        Assert.Equal(3, form.Select(f => f.Id).Distinct().Count());
        Assert.DoesNotContain(0, form.Select(f => f.Id));

        // In window pixels: the field's box at the display scale.
        var box = page.User.WindowBorderBox;
        Assert.Equal((int)MathF.Round(box.X * 2f), form[1].X);
        Assert.Equal((int)MathF.Round(box.Y * 2f), form[1].Y);
        Assert.Equal((int)MathF.Round(box.Width * 2f), form[1].Width);
        Assert.True(form[2].Y > form[1].Y);
    }

    [Fact]
    public void MovingTheFocusLeavesOneFieldAndEntersTheNext()
    {
        using var session = HeadlessSession.Create(300, 220);
        var page = SignIn(session);
        page.User.Focus();
        session.PumpFrames(1);
        int user = _platform.Form[1].Id, password = _platform.Form[2].Id;

        page.Password.Focus();
        session.PumpFrames(1);

        Assert.Equal([$"entered {user}", $"exited {user}", $"entered {password}"], _platform.Calls);
    }

    [Fact]
    public void ATypedValueIsToldOncePerPass()
    {
        using var session = HeadlessSession.Create(300, 220);
        var page = SignIn(session);
        page.User.Focus();
        session.PumpFrames(1);
        int user = _platform.Form[1].Id;

        session.Window.TypeText("fredrik");
        session.PumpFrames(2);

        Assert.Equal([$"entered {user}", $"value {user} fredrik"], _platform.Calls);
    }

    [Fact]
    public void AFillReplacesTheValuesAsAPasteAndTheAppHearsIt()
    {
        using var session = HeadlessSession.Create(300, 220);
        var page = SignIn(session);
        string? heard = null;
        page.Password.TextChanged = v => heard = v;
        page.User.Focus();
        session.PumpFrames(1);
        int user = _platform.Form[1].Id, password = _platform.Form[2].Id;

        session.Application.PrimaryWindow.ApplyAutofill([(user, "test-user"), (password, "test-secret")]);
        session.PumpFrames(2);

        Assert.Equal("test-user", page.User.Text);
        Assert.Equal("test-secret", page.Password.Text);
        Assert.Equal("test-secret", heard);
        // Each told once, and the focused field's fill is not told again as if typed.
        Assert.Equal([$"entered {user}", $"value {user} test-user", $"value {password} test-secret"], _platform.Calls);
        // One edit, as a paste: Ctrl+Z takes the fill back.
        Assert.True(page.User.CanUndo);
    }

    [Fact]
    public void AFillForAFieldTheFormDoesNotHoldChangesNothing()
    {
        using var session = HeadlessSession.Create(300, 220);
        var page = SignIn(session);
        page.User.Focus();
        session.PumpFrames(1);

        session.Application.PrimaryWindow.ApplyAutofill([(int.MaxValue, "test-user")]);

        Assert.Equal("", page.User.Text);
        Assert.Single(_platform.Calls);
    }

    [Fact]
    public void TheFormLeavingTheWindowIsToldOnce()
    {
        using var session = HeadlessSession.Create(300, 220);
        var page = SignIn(session);
        page.User.Focus();
        session.PumpFrames(1);

        // The page after a sign-in: no fields.
        session.Application.SetRoot(Box.New().Padding(10f).Children(Button.New("Library")));
        session.PumpFrames(3);

        Assert.Equal(1, _platform.Calls.Count(c => c == "gone"));
        Assert.Equal("gone", _platform.Calls[^1]);
    }

    /// <summary>A phone's keyboard lays the page out shorter, and a centred form moves up: the
    /// service's list of logins, which sits under the field, has to be told where it went.</summary>
    [Fact]
    public void TheFocusedFieldMovingIsToldWithItsNewPlace()
    {
        using var session = HeadlessSession.Create(300, 400);
        var user = TextInput.New("");
        user.InputKind = TextInputKind.Username;
        var password = TextInput.New("");
        password.Masked = true;
        // A form centred in the page, as Aperture's sign-in is.
        session.Application.SetRoot(Flex.Column(gap: 8).JustifyContent(JustifyContent.Center).Children(user, password));
        session.PumpFrames(2);
        user.Focus();
        session.PumpFrames(1);
        var before = _platform.Form[0];

        session.Window.SetKeyboardInset(200f);
        session.PumpFrames(2);

        Assert.Equal([$"entered {before.Id}", $"moved {before.Id}"], _platform.Calls);
        Assert.Equal(before.Y - 100, _platform.Place.Y);
        Assert.Equal((int)MathF.Round(user.WindowBorderBox.Y), _platform.Place.Y);
    }

    [Fact]
    public void AButtonTakingTheFocusLeavesTheField()
    {
        using var session = HeadlessSession.Create(300, 220);
        var page = SignIn(session);
        page.User.Focus();
        session.PumpFrames(1);
        int user = _platform.Form[1].Id;

        session.Window.PressKey(KeyCode.Tab);   // to the password
        session.Window.PressKey(KeyCode.Tab);   // to Connect
        session.PumpFrames(1);

        Assert.Equal($"exited {_platform.Form[2].Id}", _platform.Calls[^1]);
        Assert.Contains($"exited {user}", _platform.Calls);
    }
}
