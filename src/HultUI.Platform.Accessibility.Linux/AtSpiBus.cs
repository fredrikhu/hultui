using System.Runtime.Versioning;
using Tmds.DBus.Protocol;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// The signals the bridge sends to assistive technology: the a11y bus's, or, in tests, a
/// recorder's, so the event stream can be checked without a bus.
/// </summary>
[SupportedOSPlatform("linux")]
internal interface IAtSpiSignals
{
    void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd);
    void EmitPropertyChange(string path, string atSpiProperty, string newValue);
    /// <summary><c>property-change:accessible-value</c> with the number now: a slider's, a progress bar's.</summary>
    void EmitValueChanged(string path, double value);
    void EmitRoleChange(string path, uint role);
    /// <summary><c>attributes-changed</c>. Nothing by default: most of the tests' recorders are of other
    /// signals.</summary>
    void EmitAttributeChange(string path, string attribute, string value) { }
    void EmitStateChanged(string path, string state, bool active);
    void EmitTextChanged(string path, bool insert, int offset, string text);
    void EmitTextCaretMoved(string path, int offset);
    void EmitTextSelectionChanged(string path);
    void EmitTextAttributesChanged(string path) { }
    void EmitAnnouncement(string path, string text, int politeness);
    void EmitWindowEvent(string member, string path, string title) { }
    void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node);
    void EmitCacheRemove(string path);
}

/// <summary>
/// Whether assistive technology is on: <c>org.a11y.Status</c>'s <c>IsEnabled</c> or
/// <c>ScreenReaderEnabled</c>, which Orca and accerciser set on the session bus. The bus's, or,
/// in tests, a stand-in that is switched by hand.
/// </summary>
[SupportedOSPlatform("linux")]
internal interface IAtSpiStatus
{
    /// <summary>Calls <paramref name="changed"/> with the status now and then whenever it changes,
    /// on any thread: it watches for changes first, then reads the status, so a change between the
    /// two is not lost. The first read normally reports before this returns.</summary>
    void WatchStatus(Action<bool> changed);
}

/// <summary>
/// Reads <c>org.a11y.Status</c> again each time it says it changed, one read at a time. A read is
/// two D-Bus round trips on a thread-pool thread; a read queued for each change ran alongside the
/// others and told its answer when it finished, so a burst of changes faster than a round trip
/// (on, off, on) could end on an older answer than the last: the bridge off while Orca runs. Now
/// a change that comes while a read is out makes the reader read again once it is done, so the
/// answers are told in the order they were read, and the last read begins after the last change.
/// </summary>
internal sealed class AtSpiStatusReader(Func<bool> read, Action<bool> changed)
{
    // Changes since the running read began, and whether a read is running (1) or not (0).
    private int _changes;
    private int _reading;

    /// <summary>
    /// Watches the status: <paramref name="subscribe"/> hands the reader's change handler to the
    /// change signal first, and then the first read goes through the reader, on this thread unless a
    /// change's read is already out. The bridge read the status and subscribed after: a change
    /// between the two (Orca starting as the window opens) was never read, and the bridge stayed
    /// off until the next change; its own read also ran beside the reader's, unserialized.
    /// </summary>
    public static AtSpiStatusReader Watch(Action<Action> subscribe, Func<bool> read, Action<bool> changed)
    {
        var reader = new AtSpiStatusReader(read, changed);
        subscribe(reader.Changed);
        reader.ReadFirst();
        return reader;
    }

    /// <summary>The first read, on the calling thread; when a change's read is out already, that
    /// one reads again once it is done, so the last read still begins after the last change.</summary>
    private void ReadFirst()
    {
        Interlocked.Increment(ref _changes);
        if (Interlocked.CompareExchange(ref _reading, 1, 0) == 0) ReadUntilQuiet();
    }

    /// <summary>The status changed: read it, unless a read is out, which then reads again.</summary>
    public void Changed()
    {
        Interlocked.Increment(ref _changes);
        if (Interlocked.CompareExchange(ref _reading, 1, 0) == 0)
            ThreadPool.QueueUserWorkItem(static state => ((AtSpiStatusReader)state!).ReadUntilQuiet(), this);
    }

    private void ReadUntilQuiet()
    {
        do
        {
            Interlocked.Exchange(ref _changes, 0);
            changed(read());
            Volatile.Write(ref _reading, 0);
            // A change that came during the read, and found it running, left its read to this one.
        }
        while (Volatile.Read(ref _changes) != 0 && Interlocked.CompareExchange(ref _reading, 1, 0) == 0);
    }
}

/// <summary>
/// Owns the two D-Bus connections the AT-SPI protocol needs — the session bus
/// (used only to discover the a11y bus address) and the a11y bus itself — plus
/// the outgoing traffic the bridge produces: the <c>Socket.Embed</c>
/// registration and the accessible-event signals.
/// </summary>
/// <remarks>
/// Incoming method calls are answered by the <see cref="IPathMethodHandler"/>s
/// the bridge registers through <see cref="AddMethodHandler"/>; this class only
/// deals with the calls and signals the application <em>originates</em>.
/// </remarks>
[SupportedOSPlatform("linux")]
internal sealed class AtSpiBus : IAtSpiSignals, IAtSpiStatus, IDisposable
{
    private readonly DBusConnection _session;
    private readonly DBusConnection _a11y;

    /// <summary>Our unique bus name on the a11y bus (e.g. <c>:1.42</c>).</summary>
    public string BusName { get; }

    /// <summary>The desktop reference returned by Embed — the parent of our root.</summary>
    public (string BusName, string Path) Desktop { get; private set; } =
        (AtSpiConstants.RegistryService, AtSpiConstants.RegistryRootPath);

    private AtSpiBus(DBusConnection session, DBusConnection a11y, string busName)
    {
        _session = session;
        _a11y = a11y;
        BusName = busName;
    }

    /// <summary>
    /// Connects the session bus, discovers the a11y bus via
    /// <c>org.a11y.Bus.GetAddress</c>, and connects it. Returns null when no
    /// a11y bus is reachable — the caller then stays on the null bridge.
    /// </summary>
    public static AtSpiBus? Open()
    {
        var sessionAddress = DBusAddress.Session;
        if (sessionAddress is null) return null;

        DBusConnection? session = null;
        DBusConnection? a11y = null;
        try
        {
            session = new DBusConnection(sessionAddress);
            session.ConnectAsync().GetAwaiter().GetResult();

            string? a11yAddress = QueryA11yBusAddress(session);
            if (string.IsNullOrEmpty(a11yAddress)) { session.Dispose(); return null; }

            a11y = new DBusConnection(a11yAddress);
            a11y.ConnectAsync().GetAwaiter().GetResult();

            string busName = a11y.UniqueName ?? "";
            return new AtSpiBus(session, a11y, busName);
        }
        catch
        {
            a11y?.Dispose();
            session?.Dispose();
            return null;
        }
    }

    private static string? QueryA11yBusAddress(DBusConnection session)
    {
        using var writer = session.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: AtSpiConstants.A11yBusService,
            path: AtSpiConstants.A11yBusPath,
            @interface: AtSpiConstants.A11yBusInterface,
            member: "GetAddress",
            signature: "",
            flags: MessageFlags.None);

        return session.CallMethodAsync(
            writer.CreateMessage(),
            static (Message message, object? _) => message.GetBodyReader().ReadString(),
            null).GetAwaiter().GetResult();
    }

    public void AddMethodHandler(IPathMethodHandler handler) => _a11y.AddMethodHandler(handler);

    // ──── org.a11y.Status: whether assistive technology is on (seam W11). Orca and
    // accerciser set IsEnabled (and Orca ScreenReaderEnabled) on the session bus.

    /// <summary>Whether <c>org.a11y.Status</c> says assistive technology is on.</summary>
    public bool ReadStatus() => ReadStatusProperty("IsEnabled") || ReadStatusProperty("ScreenReaderEnabled");

    private bool ReadStatusProperty(string name)
    {
        try
        {
            using var writer = _session.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: AtSpiConstants.A11yBusService,
                path: AtSpiConstants.A11yBusPath,
                @interface: "org.freedesktop.DBus.Properties",
                member: "Get",
                signature: "ss",
                flags: MessageFlags.None);
            writer.WriteString(AtSpiConstants.StatusInterface);
            writer.WriteString(name);
            return _session.CallMethodAsync(
                writer.CreateMessage(),
                static (Message message, object? _) => message.GetBodyReader().ReadVariantValue().GetBool(),
                null).GetAwaiter().GetResult();
        }
        catch
        {
            return false;   // no status to read: nobody said assistive technology is on
        }
    }

    /// <summary>Calls <paramref name="changed"/> with the status now, then, on a thread-pool
    /// thread, whenever <c>org.a11y.Status</c>'s properties change: subscribed before the first
    /// read, one read at a time, the last one begun after the last change
    /// (<see cref="AtSpiStatusReader"/>).</summary>
    public void WatchStatus(Action<bool> changed) =>
        AtSpiStatusReader.Watch(SubscribeToStatus, ReadStatus, changed);

    private void SubscribeToStatus(Action onChange)
    {
        try
        {
            var rule = new MatchRule
            {
                Type = MessageType.Signal,
                Interface = "org.freedesktop.DBus.Properties",
                Member = "PropertiesChanged",
                Path = AtSpiConstants.A11yBusPath,
            };
            _session.AddMatchAsync(rule,
                static (Message _, object? _) => true,
                (Exception? ex, bool _, object? _, object? _) =>
                {
                    if (ex is null) onChange();
                },
                ObserverFlags.None, null, null, false).GetAwaiter().GetResult();
        }
        catch
        {
            // Without the signal the status read at start stands.
        }
    }

    /// <summary>
    /// Registers the application root with the AT-SPI registry via
    /// <c>org.a11y.atspi.Socket.Embed</c>, passing our root reference and
    /// storing the desktop reference the registry returns (our root's parent).
    /// </summary>
    public bool RegisterApplication()
    {
        try
        {
            var writer = _a11y.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: AtSpiConstants.RegistryService,
                path: AtSpiConstants.RegistryRootPath,
                @interface: AtSpiConstants.SocketInterface,
                member: "Embed",
                signature: "(so)",
                flags: MessageFlags.None);
            AtSpiMarshal.WriteObjectRef(ref writer, BusName, AtSpiConstants.RootPath);
            var message = writer.CreateMessage();
            writer.Dispose();

            Desktop = _a11y.CallMethodAsync(
                message,
                static (Message message, object? _) =>
                {
                    var reader = message.GetBodyReader();
                    return AtSpiMarshal.ReadObjectRef(ref reader);
                },
                null).GetAwaiter().GetResult();
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ──── Accessible-event signals. All are broadcast (null destination); the
    // registry and any listening AT match on interface/member/path.

    public void EmitChildrenChanged(string parentPath, string childPath, int index, bool isAdd) =>
        EmitEvent("ChildrenChanged", parentPath, isAdd ? "add" : "remove", index, 0,
            (ref MessageWriter w) => AtSpiMarshal.WriteVariantObjectRef(ref w, BusName, childPath));

    public void EmitPropertyChange(string path, string atSpiProperty, string newValue) =>
        EmitEvent("PropertyChange", path, atSpiProperty, 0, 0,
            (ref MessageWriter w) => w.WriteVariantString(newValue));

    /// <summary>
    /// A range's value changed: <c>accessible-value</c> with the value as a double, as GTK 4 sends it
    /// (gtkatspicontext.c, for GTK_ACCESSIBLE_PROPERTY_VALUE_NOW) and as Chromium's AtkValue does
    /// (ax_platform_node_auralinux.cc, OnValueChanged, only for a range value). at-spi2-atk sends
    /// an int32 0 there and leaves the client to read <c>CurrentValue</c>; the value itself saves it
    /// the round trip.
    /// </summary>
    public void EmitValueChanged(string path, double value) =>
        EmitEvent("PropertyChange", path, AtSpiConstants.PropAccessibleValue, 0, 0,
            (ref MessageWriter w) =>
            {
                w.WriteSignature("d");
                w.WriteDouble(value);
            });

    /// <summary>The role, as at-spi2-atk sends it: a uint32, where the other properties are strings.</summary>
    public void EmitRoleChange(string path, uint role) =>
        EmitEvent("PropertyChange", path, AtSpiConstants.PropAccessibleRole, 0, 0,
            (ref MessageWriter w) => w.WriteVariantUInt32(role));

    /// <summary>One of the object's attributes (<c>GetAttributes</c>), with its value now, which libatspi
    /// writes into the attributes a client has it cache. Never empty: libatspi then drops them all and
    /// still counts them as cached, so such a client reads none, and no later change, from then on
    /// (atspi-event-listener.c, cache_process_attributes_changed; seen with 2.60.7).</summary>
    public void EmitAttributeChange(string path, string attribute, string value) =>
        EmitEvent("AttributesChanged", path, attribute, 0, 0, (ref MessageWriter w) => w.WriteVariantString(value));

    public void EmitStateChanged(string path, string state, bool active) =>
        EmitEvent("StateChanged", path, state, active ? 1 : 0, 0,
            static (ref MessageWriter w) => w.WriteVariantInt32(0));

    /// <summary>Text removed or added (<paramref name="insert"/>) at an offset, with its number of characters
    /// and the text.</summary>
    public void EmitTextChanged(string path, bool insert, int offset, string text) =>
        EmitEvent("TextChanged", path, insert ? "insert" : "delete", offset, AtSpiText.CharacterCount(text),
            (ref MessageWriter w) => w.WriteVariantString(text));

    public void EmitTextCaretMoved(string path, int offset) =>
        EmitEvent("TextCaretMoved", path, "", offset, 0, static (ref MessageWriter w) => w.WriteVariantInt32(0));

    public void EmitTextSelectionChanged(string path) =>
        EmitEvent("TextSelectionChanged", path, "", 0, 0, static (ref MessageWriter w) => w.WriteVariantInt32(0));

    public void EmitTextAttributesChanged(string path) =>
        EmitEvent("TextAttributesChanged", path, "", 0, 0, static (ref MessageWriter w) => w.WriteVariantInt32(0));

    /// <summary>
    /// An announcement (seam A2): <c>Object:Announcement</c>, AT-SPI 2.46's, which Orca speaks;
    /// the politeness is detail1 (<see cref="AtSpiConstants.LivePolite"/>, assertive).
    /// </summary>
    public void EmitAnnouncement(string path, string text, int politeness) =>
        EmitEvent("Announcement", path, "", politeness, 0, (ref MessageWriter w) => w.WriteVariantString(text));

    /// <summary>The window came to the front (<c>Activate</c>) or left it (<c>Deactivate</c>), with its
    /// title, as ATK's windows tell it.</summary>
    public void EmitWindowEvent(string member, string path, string title) =>
        EmitEvent(member, path, "", 0, 0, (ref MessageWriter w) => w.WriteVariantString(title), AtSpiConstants.EventWindowInterface);

    // ──── Cache signals. Keep AT clients' object caches warm so libatspi does
    // not treat every node we later signal as transient (and mark it defunct).

    public void EmitCacheAdd(IAtSpiTree tree, AtSpiAccessible node) =>
        EmitCacheSignal("AddAccessible", "((so)(so)(so)iiassusau)",
            (ref MessageWriter w) => AtSpiMarshal.WriteCacheItem(ref w, tree, node));

    public void EmitCacheRemove(string path) =>
        EmitCacheSignal("RemoveAccessible", "(so)",
            (ref MessageWriter w) => AtSpiMarshal.WriteObjectRef(ref w, BusName, path));

    private void EmitCacheSignal(string member, string signature, WriteAnyData writeBody)
    {
        try
        {
            var writer = _a11y.GetMessageWriter();
            writer.WriteSignalHeader(
                destination: null!,
                path: AtSpiConstants.CachePath,
                @interface: AtSpiConstants.CacheInterface,
                member: member,
                signature: signature);
            writeBody(ref writer);
            var message = writer.CreateMessage();
            writer.Dispose();
            _a11y.TrySendMessage(message);
        }
        catch
        {
            // A dropped cache signal only means the client falls back to
            // GetItems / per-object queries — never fatal.
        }
    }

    private delegate void WriteAnyData(ref MessageWriter writer);

    private void EmitEvent(string member, string sourcePath, string detail, int detail1, int detail2, WriteAnyData writeAnyData,
        string iface = AtSpiConstants.EventObjectInterface)
    {
        try
        {
            var writer = _a11y.GetMessageWriter();
            // Signal signature: s detail, i detail1, i detail2, v any_data, (so) application.
            writer.WriteSignalHeader(
                destination: null!,
                path: sourcePath,
                @interface: iface,
                member: member,
                signature: "siiv(so)");
            writer.WriteString(detail);
            writer.WriteInt32(detail1);
            writer.WriteInt32(detail2);
            writeAnyData(ref writer);
            AtSpiMarshal.WriteObjectRef(ref writer, BusName, AtSpiConstants.RootPath);
            var message = writer.CreateMessage();
            writer.Dispose();

            _a11y.TrySendMessage(message);
        }
        catch
        {
            // A dropped notification must never take down the UI thread; the
            // next structural rebuild re-syncs the client's tree anyway.
        }
    }

    public void Dispose()
    {
        _a11y.Dispose();
        _session.Dispose();
    }
}
