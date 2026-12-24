using Aperture.Core.Requests;
using Aperture.Core.Testing;
using Xunit;

namespace Aperture.Tests;

/// <summary>
/// The fakes' record of what they were asked (<see cref="CallLog"/>), which the app adds to from
/// several threads at once: <c>AFullContinueWatchingRowsSeeAllIsEverythingPartWatched</c> failed now
/// and then for a call that was made, answered and lost from the list.
/// </summary>
public class CallLogTests
{
    private const int Threads = 6, Each = 5_000;

    [Fact]
    public void ALibraryAskedFromSeveralThreads_KeepsEveryCall()
    {
        var library = new FakeMediaLibrary();
        AskFromEveryThread(n => _ = library.GetResumeAsync(n));
        Assert.Equal(Threads * Each, library.Calls.Count);
        Assert.Equal(Threads * Each, library.Calls.Distinct().Count());
    }

    [Fact]
    public void ARequestServerAskedFromSeveralThreads_KeepsEveryCall()
    {
        var requests = new FakeRequestServer();
        AskFromEveryThread(n => _ = requests.GetDetailAsync(DiscoverKind.Movie, n));
        Assert.Equal(Threads * Each, requests.Calls.Count);
        Assert.Equal(Threads * Each, requests.Calls.Distinct().Count());
    }

    /// <summary>A test goes through the calls while a load adds one: it goes through those there were.</summary>
    [Fact]
    public void GoingThroughTheCalls_IsNotDisturbedByANewOne()
    {
        var log = new CallLog { "one", "two" };
        var seen = new List<string>();
        foreach (var call in log)
        {
            log.Add(call + " again");
            seen.Add(call);
        }
        Assert.Equal(["one", "two"], seen);
        Assert.Equal(["one", "two", "one again", "two again"], log);
        Assert.Equal("two again", log[^1]);
        Assert.Equal(2, log.IndexOf("one again"));

        log.Clear();
        Assert.Empty(log);
        Assert.Equal(-1, log.IndexOf("one"));
    }

    /// <summary>Threads of their own that start together, each with numbers no other has.</summary>
    private static void AskFromEveryThread(Action<int> ask)
    {
        using var start = new Barrier(Threads);
        Exception? failed = null;
        var threads = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                for (int i = 0; i < Each; i++) ask(t * Each + i);
            }
            catch (Exception e) { failed = e; }   // a list grown by two threads at once can throw as well
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Assert.Null(failed);
    }
}
