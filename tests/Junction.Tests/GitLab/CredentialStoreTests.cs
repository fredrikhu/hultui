using HultUI;
using HultUI.Core.Platform;
using Xunit;

namespace Junction.Tests.GitLab;

/// <summary>
/// The platforms' real stores, under a throw-away service name that is deleted again in the same
/// test: the Windows Credential Manager, and on Linux the Secret Service, which writes to the
/// keyring of the session running the tests and so runs only with <c>HULTUI_KEYRING_TESTS=1</c>
/// (CI's keyring job sets it, on a private session bus with a throw-away GNOME Keyring).
/// </summary>
public class CredentialStoreTests
{
    [Fact]
    public void ASecretRoundTripsThroughTheOsStoreAndCanBeDeleted()
    {
        if (!OperatingSystem.IsWindows()) return;
        var store = new WindowsCredentialStore();
        var service = "junction-tests|" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Null(store.Read(service, "token"));
            Assert.True(store.Write(service, "token", "glpat-Ünïcode-ok-1234"));
            Assert.Equal("glpat-Ünïcode-ok-1234", store.Read(service, "token"));

            Assert.True(store.Write(service, "token", "replaced"));
            Assert.Equal("replaced", store.Read(service, "token"));

            Assert.True(store.Delete(service, "token"));
            Assert.Null(store.Read(service, "token"));
            Assert.True(store.Delete(service, "token"));    // gone already: still the outcome asked for
        }
        finally
        {
            store.Delete(service, "token");
        }
    }

    [Fact]
    public void AValueTooLongForAGenericCredentialIsRefusedNotTruncated()
    {
        if (!OperatingSystem.IsWindows()) return;
        var store = new WindowsCredentialStore();
        var service = "junction-tests|" + Guid.NewGuid().ToString("N");

        Assert.False(store.Write(service, "token", new string('x', 1281)));
        Assert.Null(store.Read(service, "token"));
    }

    /// <summary>Linux has a store wherever libsecret is installed; whether a Secret Service answers
    /// is learned on the first call (<see cref="SecretServiceCredentialStore.Unavailable"/>).</summary>
    [Fact]
    public void TheDefaultStoreMatchesThePlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.IsType<WindowsCredentialStore>(CredentialStore.Default);
            Assert.Equal("the Windows Credential Manager", CredentialStore.DefaultName);
        }
        else if (OperatingSystem.IsLinux() && SecretServiceCredentialStore.TryCreate(out _) is not null)
            Assert.IsType<SecretServiceCredentialStore>(CredentialStore.Default);
        else
        {
            Assert.IsType<NoCredentialStore>(CredentialStore.Default);
            Assert.Null(CredentialStore.DefaultName);
        }
    }

    [Fact]
    public void WithoutLibsecretLinuxSaysWhyThereIsNoStore()
    {
        if (OperatingSystem.IsLinux() && Environment.Is64BitProcess) return;
        Assert.Null(SecretServiceCredentialStore.TryCreate(out var reason));
        Assert.Equal("the Secret Service store is for 64-bit Linux", reason);
    }

    [KeyringFact]
    public void ASecretRoundTripsThroughTheSecretServiceAndCanBeDeleted()
    {
        var store = SecretServiceCredentialStore.TryCreate(out var reason);
        Assert.True(store is not null, reason);
        var service = "junction-tests|" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Null(store.Read(service, "token"));
            Assert.True(store.Write(service, "token", "glpat-Ünïcode-ok-1234"), store.Unavailable);
            Assert.Equal("glpat-Ünïcode-ok-1234", store.Read(service, "token"));
            // Another account under the same service is another entry.
            Assert.Null(store.Read(service, "refresh"));

            Assert.True(store.Write(service, "token", "replaced"));
            Assert.Equal("replaced", store.Read(service, "token"));

            Assert.True(store.Delete(service, "token"));
            Assert.Null(store.Read(service, "token"));
            Assert.True(store.Delete(service, "token"));    // gone already: still the outcome asked for
            Assert.Null(store.Unavailable);
        }
        finally
        {
            store?.Delete(service, "token");
        }
    }

    /// <summary>A Linux test that writes to the session's real keyring: opt-in.</summary>
    private sealed class KeyringFactAttribute : FactAttribute
    {
        public KeyringFactAttribute()
        {
            if (!OperatingSystem.IsLinux()) Skip = "The Secret Service is Linux's.";
            else if (Environment.GetEnvironmentVariable("HULTUI_KEYRING_TESTS") != "1")
                Skip = "Writes to this session's keyring: set HULTUI_KEYRING_TESTS=1 to run.";
        }
    }
}
