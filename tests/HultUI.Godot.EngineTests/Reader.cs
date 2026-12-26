using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;

namespace HultUI.Godot.EngineTests;

/// <summary>Reads the game's window as a screen reader on Windows does: a UI Automation client, on a thread of its own,
/// since the game's main thread has to answer it.</summary>
public sealed class Reader : IDisposable
{
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;
    private readonly nint _window;
    private IUIAutomation _client = null!;
    private IUIAutomationElement _root = null!;
    private Events? _events;

    /// <summary>What it was told, oldest first: <c>focus: button "Save"</c>, <c>live: text "Saved"</c>. In the game's own
    /// process UI Automation tells everything twice, with each kind of Godot's elements.</summary>
    public ConcurrentQueue<string> Heard { get; } = new();

    public Reader(nint window)
    {
        _window = window;
        _thread = new Thread(Run) { IsBackground = true, Name = "Reader" };
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private void Run()
    {
        foreach (var work in _work.GetConsumingEnumerable()) work();
    }

    /// <summary>Does it on the reader's thread. Await it: the game has to go on meanwhile.</summary>
    public Task<T> Ask<T>(Func<IUIAutomation, IUIAutomationElement, T> ask)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            try
            {
                _client ??= new CUIAutomation8Class();
                _root ??= _client.ElementFromHandle(_window);
                answer.SetResult(ask(_client, _root));
            }
            catch (Exception e)
            {
                answer.SetException(e);
            }
        });
        return answer.Task;
    }

    /// <summary>Asks the element with that name or value.</summary>
    public Task<T> Of<T>(string says, Func<IUIAutomationElement, T> ask) => Ask((client, root) =>
        ask(root.FindFirst(TreeScope.TreeScope_Descendants, client.CreateOrCondition(
            client.CreatePropertyCondition(30005 /* Name */, says), client.CreatePropertyCondition(30045 /* Value */, says)))
            ?? throw new CheckFailed($"the reader finds no \"{says}\"")));

    public Task Do<TPattern>(string says, int pattern, Action<TPattern> act) => Of(says, e =>
    {
        act((TPattern)(e.GetCurrentPattern(pattern) ?? throw new CheckFailed($"\"{says}\" has no {typeof(TPattern).Name}")));
        return true;
    });

    public Task Listen() => Ask((client, root) =>
    {
        _events = new Events(this);
        client.AddFocusChangedEventHandler(null, _events);
        client.AddAutomationEventHandler(20024 /* LiveRegionChanged */, root, TreeScope.TreeScope_Subtree, null, _events);
        client.AddPropertyChangedEventHandler(root, TreeScope.TreeScope_Subtree, null, _events,
            [30005 /* Name */, 30045 /* Value */, 30086 /* ToggleState */, 30047 /* RangeValue */, 30070 /* ExpandCollapseState */, 30010 /* IsEnabled */]);
        client.AddStructureChangedEventHandler(root, TreeScope.TreeScope_Subtree, null, _events);
        return true;
    });

    /// <summary>The tree under the window, one line for each element, as the reader walks it.</summary>
    public Task<string> Tree() => Ask((client, root) =>
    {
        var lines = new System.Text.StringBuilder();
        Walk(client.ControlViewWalker, root, 0);
        return lines.ToString();

        void Walk(IUIAutomationTreeWalker walker, IUIAutomationElement element, int depth)
        {
            try { WalkOne(walker, element, depth); }
            // It went meanwhile.
            catch (COMException e) when ((uint)e.HResult is 0x80040201) { }
        }

        void WalkOne(IUIAutomationTreeWalker walker, IUIAutomationElement element, int depth)
        {
            var box = element.CurrentBoundingRectangle;
            lines.Append(' ', depth * 2).Append($"{(element.CurrentLocalizedControlType)} \"{element.CurrentName}\"")
                .Append($" [{box.left},{box.top} {box.right - box.left}x{box.bottom - box.top}]").Append('\n');
            for (var child = walker.GetFirstChildElement(element); child is not null; child = walker.GetNextSiblingElement(child))
                Walk(walker, child, depth + 1);
        }
    });

    public void Dispose()
    {
        if (_events is not null) _work.Add(() => _client.RemoveAllEventHandlers());
        _work.CompleteAdding();
    }

    [ComVisible(true)]
    private sealed class Events(Reader reader) : IUIAutomationFocusChangedEventHandler, IUIAutomationEventHandler,
        IUIAutomationPropertyChangedEventHandler, IUIAutomationStructureChangedEventHandler
    {
        private void Say(string what, IUIAutomationElement sender, string more = "")
        {
            string name;
            try { name = $"{sender.CurrentLocalizedControlType} \"{sender.CurrentName}\""; }
            catch (Exception e) { name = "gone: " + e.Message; }
            reader.Heard.Enqueue($"{what}: {name}{more}");
        }

        public void HandleFocusChangedEvent(IUIAutomationElement sender) => Say("focus", sender);
        public void HandleAutomationEvent(IUIAutomationElement sender, int eventId) => Say("live", sender);
        public void HandlePropertyChangedEvent(IUIAutomationElement sender, int property, object value) => Say($"property {property}", sender, $" = {value}");
        public void HandleStructureChangedEvent(IUIAutomationElement sender, StructureChangeType kind, int[] id) => Say(kind.ToString(), sender);
    }
}
