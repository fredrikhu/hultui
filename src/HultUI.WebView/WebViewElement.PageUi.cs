using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.WebView;

// Inside an element, Box and Flex name its own layout members, and Text is the HultUI.Text
// namespace; the builders are reached by these names instead.
using BoxBuilder = HultUI.Core.Builders.Box;
using FlexBuilder = HultUI.Core.Builders.Flex;
using TextBuilder = HultUI.Core.Builders.Text;

/// <summary>
/// The page's own menus and dialogs, drawn by HultUI rather than the engine: a context menu
/// and <c>alert</c>/<c>confirm</c>/<c>prompt</c> look like the rest of the application, sit
/// in its overlay layer, take its keyboard and are in its accessibility tree.
/// </summary>
public partial class WebViewElement
{
    // ──── Context menu ────

    private void ShowPageMenu(WebContextMenuRequest request)
    {
        if (!IsHosted || OverlayHost is not Window window) { request.Dismiss(); return; }

        float scale = window.DisplayScale;
        var box = window.ContentBoxInWindow(this);
        var at = new Point(box.X + request.X / scale, box.Y + request.Y / scale);

        // While the menu is open the keyboard is the menu's: arrows, Enter and Escape must
        // reach HultUI, not the page. It goes back to the page when the menu closes.
        bool pageHadKeyboard = IsFocused;
        if (pageHadKeyboard) _controller?.Blur();

        window.OpenContextMenu(MenuItems(request.Items, request), at, onClosed: () =>
        {
            request.Dismiss(); // nothing chosen, unless an item already answered
            if (pageHadKeyboard && IsFocused && IsHosted) _controller?.Focus(FocusReason.Programmatic);
        });
    }

    private static List<ContextMenuItem> MenuItems(IReadOnlyList<WebContextMenuItem> items, WebContextMenuRequest request)
    {
        var menu = new List<ContextMenuItem>(items.Count);
        foreach (var item in items)
        {
            if (item.Kind == WebContextMenuItemKind.Separator)
            {
                menu.Add(ContextMenuItem.Separator());
                continue;
            }
            menu.Add(new ContextMenuItem
            {
                Label = item.Label,
                ShortcutHint = item.ShortcutHint,
                IsDisabled = !item.IsEnabled,
                IsChecked = item.Kind is WebContextMenuItemKind.CheckBox or WebContextMenuItemKind.Radio ? item.IsChecked : null,
                Children = item.Kind == WebContextMenuItemKind.Submenu ? MenuItems(item.Children, request) : null,
                Action = item.Kind == WebContextMenuItemKind.Submenu ? null : () => request.Select(item),
            });
        }
        return menu;
    }

    // ──── Drags over the page ────

    private bool _dragInPage;

    /// <summary>
    /// Hands a drag from outside HultUI on to the page: files from the desktop, or a drag the
    /// page itself started, which the operating system brings back to the window. A drag
    /// between HultUI elements carries no platform data and is not the page's. Returns whether
    /// the page takes it here.
    /// </summary>
    private bool Drag(WebDragAction action, Point at, DragData data, KeyModifiers modifiers)
    {
        if (_controller is null || OverlayHost is not Window window) return false;
        bool fromOutside = data.NativeData != 0 || data.HasFiles || data.HasText;
        if (!fromOutside) return false;

        switch (action)
        {
            case WebDragAction.Enter:
                _dragInPage = true;
                break;
            case WebDragAction.Over when !_dragInPage:
                // An Over without an Enter: the element was rebuilt under the drag. Enter first.
                _dragInPage = true;
                Send(WebDragAction.Enter);
                break;
            case WebDragAction.Leave or WebDragAction.Drop:
                // After a drop the window still says the drag left; the page has had its end.
                if (!_dragInPage) return false;
                _dragInPage = false;
                break;
        }
        return Send(action);

        bool Send(WebDragAction step)
        {
            // The same space and rounding as a pointer event's (see At).
            var box = ScreenContentBox;
            float scale = window.DisplayScale;
            return _controller!.SendDrag(new WebDragInput(step,
                (int)MathF.Floor((at.X - box.X) * scale), (int)MathF.Floor((at.Y - box.Y) * scale),
                data.NativeData, data.Files, data.Text, modifiers));
        }
    }

    // ──── The page's dialogs ────

    private void ShowScriptDialog(WebScriptDialogRequest request)
    {
        if (!IsHosted || OverlayHost is not { } host) { request.Cancel(); return; }

        // The dialog takes the keyboard, so its Enter and Escape and a prompt's typing are
        // HultUI's; the page gets it back after, if it had it.
        bool pageHadKeyboard = IsFocused;
        if (pageHadKeyboard) _controller?.Blur();

        var focus = FocusManager;
        var shown = Dialog.Show<bool>(host, close => ScriptDialogPanel(host, request, close, focus),
            new DialogOptions { DismissOnScrimClick = false });
        shown.ContinueWith(_ =>
        {
            // Closed by the panel's own buttons, which answered; or by the element going
            // away, which did not — the page's script must not wait for ever.
            request.Cancel();
            if (pageHadKeyboard && IsHosted) Focus();
        }, TaskContinuationOptions.ExecuteSynchronously);
    }

    private static Element ScriptDialogPanel(IOverlayHost host, WebScriptDialogRequest request, IDialogController<bool> close,
        FocusManager? focus)
    {
        var theme = host.ActiveTheme ?? Theme.Light;
        var words = WebViewStrings.Current;
        // Whose page is asking, so a page cannot pass its dialog off as the application's.
        string title = request.Kind == WebScriptDialogKind.BeforeUnload
            ? words.LeavePage
            : request.Origin is { Host.Length: > 0 } origin ? words.SiteSays(origin.Host) : words.PageSays;
        string message = request.Kind == WebScriptDialogKind.BeforeUnload && request.Message.Length == 0
            ? words.ChangesMayBeLost
            : request.Message;

        TextInputElement? input = request.Kind == WebScriptDialogKind.Prompt ? TextInput.New(request.DefaultText ?? "") : null;
        void Accept() { request.Accept(input?.Text); close.Close(true); }
        void Cancel() { request.Cancel(); close.Close(false); }

        (string ok, string? cancel) = request.Kind switch
        {
            WebScriptDialogKind.Alert => (HultUIStrings.Current.Ok, null),
            WebScriptDialogKind.BeforeUnload => (words.Leave, words.Stay),
            _ => (HultUIStrings.Current.Ok, HultUIStrings.Current.Cancel),
        };
        var actions = FlexBuilder.Row(gap: 8).JustifyContent(JustifyContent.FlexEnd).AlignItems(AlignItems.Center);
        var okButton = DialogButton(ok, ButtonVariant.Primary, Accept);
        actions.ReplaceChildren(cancel is null ? [okButton] : [DialogButton(cancel, ButtonVariant.Secondary, Cancel), okButton]);

        var body = FlexBuilder.Column(gap: 16).Children(
            TextBuilder.New(title).Heading(2).FontSize(16f).FontWeight(FontWeight.Bold).TextColor(theme.TextColor),
            TextBuilder.New(message).FontSize(13f).TextColor(theme.Secondary).LineHeight(19f));
        if (input is not null) body.AddChild(input);
        body.AddChild(actions);

        var panel = BoxBuilder.New()
            .Width(420).Padding(new Thickness(20, 24, 20, 24)).CornerRadius(12f)
            .Background(theme.Surface).BorderColor(theme.Border).BorderWidth(1f)
            .BoxShadow(0, 18, 48, new Color(0, 0, 0, 90))
            .Children(body);
        // Enter answers yes and Escape no, wherever the focus is inside the dialog.
        panel.OnKeyDown(e =>
        {
            if (e.Key == KeyCode.Enter) { Accept(); e.StopPropagation = true; }
            else if (e.Key == KeyCode.Escape && cancel is not null) { Cancel(); e.StopPropagation = true; }
            else if (e.Key == KeyCode.Escape) { Accept(); e.StopPropagation = true; }
        });

        // Focus the answer the person is most likely to give — the text, or OK. Through the
        // window's focus manager, which overlay content is not given: Element.Focus() finds
        // none from inside a dialog and does nothing.
        Element first = input is not null ? input : okButton;
        if (focus is not null) Application.InvokeOnMainThread(() => focus.SetFocus(first));
        return panel;
    }

    private static Element DialogButton(string label, ButtonVariant variant, Action onClick)
    {
        var button = Button.New(label, variant);
        button.On<ClickEvent>(e => { e.StopPropagation = true; onClick(); });
        return button;
    }
}
