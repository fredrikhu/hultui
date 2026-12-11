using System.Runtime.InteropServices;
using System.Text;
using HultUI.Core.Platform;

namespace HultUI;

/// <summary>
/// Linux's keyring: the freedesktop.org Secret Service (KWallet, GNOME Keyring, KeePassXC), through
/// libsecret, the library those desktops' own apps use. An entry is an item of the default
/// collection — the login keyring, unlocked at sign-in — with a <c>service</c> and an <c>account</c>
/// attribute under the schema <see cref="SchemaName"/>, labelled with both for KWallet Manager or
/// Seahorse to show.
///
/// <para>libsecret is loaded when the store is made, not linked: a machine without it (a server, a
/// minimal container) has no store, and <see cref="TryCreate"/> says why. One with it but no Secret
/// Service to reach (no session bus, nothing providing <c>org.freedesktop.secrets</c>) learns that on
/// the first call, and <see cref="Unavailable"/> then answers every later one without asking again:
/// reads find nothing, writes fail, as <see cref="ICredentialStore"/> asks of a platform with no store.</para>
///
/// <para>Made only on 64-bit Linux (<see cref="TryCreate"/>). The calls are libsecret's synchronous ones, over D-Bus, a few milliseconds each; a locked
/// keyring asks the person to unlock it, in the desktop's own dialog. Meridian keeps its secrets the
/// same way under a schema of its own (Meridian.Core's <c>SecretServiceKeyring</c>), which its
/// command-line tool shares without HultUI.</para>
/// </summary>
public sealed unsafe class SecretServiceCredentialStore : ICredentialStore
{
    /// <summary>The schema every item carries (libsecret's <c>xdg:schema</c> attribute).</summary>
    public const string SchemaName = "org.hultui.Credential";

    private const int GIoErrorCancelled = 19;   // G_IO_ERROR_CANCELLED: a dismissed prompt, not a broken store

    private readonly nint _schema;
    private readonly nint _strHash, _strEqual;
    private readonly uint _ioErrorQuark;
    private readonly delegate* unmanaged<nint, nint, nint> _hashTableNew;
    private readonly delegate* unmanaged<nint, nint, nint, int> _hashTableInsert;
    private readonly delegate* unmanaged<nint, void> _hashTableUnref;
    private readonly delegate* unmanaged<nint, void> _errorFree;
    private readonly delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint*, int> _store;
    private readonly delegate* unmanaged<nint, nint, nint, nint*, nint> _lookup;
    private readonly delegate* unmanaged<nint, nint, nint, nint*, int> _clear;
    private readonly delegate* unmanaged<nint, void> _passwordFree;
    private readonly Lock _native = new();

    /// <summary>Why this machine's Secret Service can't be reached, once a call has found out; null
    /// while it can (or before anything has asked).</summary>
    public string? Unavailable { get; private set; }

    private SecretServiceCredentialStore(nint secret, nint glib)
    {
        _hashTableNew = (delegate* unmanaged<nint, nint, nint>)NativeLibrary.GetExport(glib, "g_hash_table_new");
        _hashTableInsert = (delegate* unmanaged<nint, nint, nint, int>)NativeLibrary.GetExport(glib, "g_hash_table_insert");
        _hashTableUnref = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(glib, "g_hash_table_unref");
        _errorFree = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(glib, "g_error_free");
        _strHash = NativeLibrary.GetExport(glib, "g_str_hash");
        _strEqual = NativeLibrary.GetExport(glib, "g_str_equal");
        var quarkFromString = (delegate* unmanaged<nint, uint>)NativeLibrary.GetExport(glib, "g_quark_from_string");
        _store = (delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint*, int>)NativeLibrary.GetExport(secret, "secret_password_storev_sync");
        _lookup = (delegate* unmanaged<nint, nint, nint, nint*, nint>)NativeLibrary.GetExport(secret, "secret_password_lookupv_sync");
        _clear = (delegate* unmanaged<nint, nint, nint, nint*, int>)NativeLibrary.GetExport(secret, "secret_password_clearv_sync");
        _passwordFree = (delegate* unmanaged<nint, void>)NativeLibrary.GetExport(secret, "secret_password_free");

        var quarkName = Marshal.StringToCoTaskMemUTF8("g-io-error-quark");
        _ioErrorQuark = quarkFromString(quarkName);
        Marshal.FreeCoTaskMem(quarkName);
        _schema = BuildSchema();
    }

    /// <summary>The store, or null with the reason when libsecret can't be loaded here.</summary>
    public static SecretServiceCredentialStore? TryCreate(out string? reason)
    {
        reason = null;
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess)
        {
            reason = "the Secret Service store is for 64-bit Linux";
            return null;
        }
        if (!NativeLibrary.TryLoad("libsecret-1.so.0", out var secret))
        {
            reason = "libsecret isn't installed (the libsecret or libsecret-1-0 package)";
            return null;
        }
        if (!NativeLibrary.TryLoad("libglib-2.0.so.0", out var glib))
        {
            reason = "GLib isn't installed";
            return null;
        }
        try
        {
            return new SecretServiceCredentialStore(secret, glib);
        }
        catch (EntryPointNotFoundException e)
        {
            reason = $"this libsecret is too old ({e.Message})";
            return null;
        }
    }

    public string? Read(string service, string account)
    {
        if (Unavailable != null) return null;
        lock (_native)
        {
            using var attributes = new Attributes(this, service, account);
            nint error = 0;
            nint found = _lookup(_schema, attributes.Table, 0, &error);
            if (Failed(error)) return null;
            if (found == 0) return null;
            var value = Marshal.PtrToStringUTF8(found);
            _passwordFree(found);   // zeroes it as it frees
            return value;
        }
    }

    public bool Write(string service, string account, string secret)
    {
        if (Unavailable != null) return false;
        lock (_native)
        {
            using var attributes = new Attributes(this, service, account);
            var label = Marshal.StringToCoTaskMemUTF8($"{service} ({account})");
            int length = Encoding.UTF8.GetByteCount(secret);
            var password = Marshal.StringToCoTaskMemUTF8(secret);
            try
            {
                nint error = 0;
                // A null collection is the default one; an item with the same attributes is replaced.
                bool stored = _store(_schema, attributes.Table, 0, label, password, 0, &error) != 0;
                return !Failed(error) && stored;
            }
            finally
            {
                new Span<byte>((void*)password, length).Clear();
                Marshal.FreeCoTaskMem(password);
                Marshal.FreeCoTaskMem(label);
            }
        }
    }

    public bool Delete(string service, string account)
    {
        if (Unavailable != null) return false;
        lock (_native)
        {
            using var attributes = new Attributes(this, service, account);
            nint error = 0;
            _clear(_schema, attributes.Table, 0, &error);
            // Nothing to delete is the outcome the caller wanted: gone either way, unless it failed.
            return !Failed(error);
        }
    }

    /// <summary>Frees a GError and says whether there was one. A dismissed prompt fails the one call;
    /// anything else means the store can't be reached, and <see cref="Unavailable"/> keeps the reason.</summary>
    private bool Failed(nint error)
    {
        if (error == 0) return false;
        uint domain = *(uint*)error;
        int code = *(int*)(error + 4);
        string message = Marshal.PtrToStringUTF8(*(nint*)(error + 8)) ?? "unknown error";
        _errorFree(error);
        if (!(domain == _ioErrorQuark && code == GIoErrorCancelled))
            Unavailable = $"no Secret Service to reach: {message}";
        return true;
    }

    /// <summary>A SecretSchema, never freed: LP64 layout — name, flags, 32 {name, type} attributes,
    /// then a reserved int and seven reserved pointers (592 bytes). Zeroed, so the attribute list
    /// ends at the first null name and the flags are SECRET_SCHEMA_NONE (the schema name must match).</summary>
    private static nint BuildSchema()
    {
        const int attributeSize = 16, attributesAt = 16, size = attributesAt + 32 * attributeSize + 8 + 7 * 8;
        var schema = (byte*)NativeMemory.AllocZeroed(size);
        *(nint*)schema = Marshal.StringToCoTaskMemUTF8(SchemaName);
        string[] names = ["service", "account"];
        for (int i = 0; i < names.Length; i++)
        {
            *(nint*)(schema + attributesAt + i * attributeSize) = Marshal.StringToCoTaskMemUTF8(names[i]);
            *(int*)(schema + attributesAt + i * attributeSize + 8) = 0;   // SECRET_SCHEMA_ATTRIBUTE_STRING
        }
        return (nint)schema;
    }

    /// <summary>One entry's attributes as the GHashTable of UTF-8 strings libsecret's *v calls take.
    /// The table owns none of them; disposing frees it and them.</summary>
    private readonly struct Attributes : IDisposable
    {
        private readonly SecretServiceCredentialStore _owner;
        private readonly nint[] _strings;
        public nint Table { get; }

        public Attributes(SecretServiceCredentialStore owner, string service, string account)
        {
            _owner = owner;
            Table = owner._hashTableNew(owner._strHash, owner._strEqual);
            string[] pairs = ["service", service, "account", account];
            _strings = new nint[pairs.Length];
            for (int i = 0; i < pairs.Length; i++) _strings[i] = Marshal.StringToCoTaskMemUTF8(pairs[i]);
            for (int i = 0; i < pairs.Length; i += 2) owner._hashTableInsert(Table, _strings[i], _strings[i + 1]);
        }

        public void Dispose()
        {
            _owner._hashTableUnref(Table);
            foreach (var s in _strings) Marshal.FreeCoTaskMem(s);
        }
    }
}
