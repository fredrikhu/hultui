using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Core.Tests.Platform;

/// <summary>
/// "Open with" on a freedesktop.org desktop: what type a file is (<see cref="MimeDatabase"/>), what a
/// <c>.desktop</c> file says and how its command line opens files (<see cref="DesktopEntry"/>), and which
/// programs a type is offered, in which order (<see cref="DesktopApps"/>). Every test builds its own
/// data and config folders, so none depends on what this machine has installed.
/// </summary>
public sealed class DesktopAppsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("hultui-xdg-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private string Home => Path.Combine(_root, "home");
    private string System => Path.Combine(_root, "usr");
    private string Config => Path.Combine(_root, "config");
    private string SystemConfig => Path.Combine(_root, "etc");

    private XdgEnvironment Env(params string[] desktops) =>
        new(Home, [System], Config, [SystemConfig], desktops);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Globs(string dataDir, string text) => Write(Path.Combine(dataDir, "mime", "globs2"), text);

    private void App(string dataDir, string id, string body) =>
        Write(Path.Combine(dataDir, "applications", id), "[Desktop Entry]\nType=Application\n" + body);

    private void MimeApps(string dir, string text, string name = "mimeapps.list") => Write(Path.Combine(dir, name), text);

    // Every program is "installed": TryExec is tested on its own.
    private DesktopApps Load(XdgEnvironment env) => DesktopApps.Load(env, locale: null, which: _ => "/usr/bin/x");

    // ── What a file is ───────────────────────────────────────────────────

    [Fact]
    public void TheHeaviestGlobWins_ThenTheLongest()
    {
        Globs(System, """
            50:text/x-generic:*.txt
            60:text/plain:*.txt
            50:application/x-compressed-tar:*.tar.gz
            50:application/gzip:*.gz
            """);
        var db = MimeDatabase.Load(Env());

        Assert.Equal("text/plain", db.TypeOfName("notes.txt"));
        Assert.Equal("application/x-compressed-tar", db.TypeOfName("site.tar.gz"));
        Assert.Equal("application/gzip", db.TypeOfName("log.gz"));
    }

    [Fact]
    public void ANameIsMatchedWithoutCase_UnlessItsGlobSaysOtherwise()
    {
        Globs(System, """
            50:image/png:*.png
            50:text/x-c++src:*.C:cs
            50:text/x-csrc:*.c
            """);
        var db = MimeDatabase.Load(Env());

        Assert.Equal("image/png", db.TypeOfName("SHOT.PNG"));
        Assert.Equal("text/x-c++src", db.TypeOfName("main.C"));
        Assert.Equal("text/x-csrc", db.TypeOfName("main.c"));
    }

    [Fact]
    public void AWholeNameBeatsASuffix_AndWildcardsMatch()
    {
        Globs(System, """
            10:text/x-makefile:Makefile
            50:text/x-suffix:*file
            50:text/x-readme:README*
            40:text/x-log:*.log.[0-9]
            """);
        var db = MimeDatabase.Load(Env());

        Assert.Equal("text/x-makefile", db.TypeOfName("Makefile"));
        Assert.Equal("text/x-readme", db.TypeOfName("README.md"));
        Assert.Equal("text/x-log", db.TypeOfName("app.log.3"));
        Assert.Null(db.TypeOfName("app.log.x"));
    }

    [Fact]
    public void AMoreImportantFolderTakesAwayATypesGlobs()
    {
        Globs(System, "50:application/x-old:*.dat\n50:application/x-keep:*.keep\n");
        Globs(Home, "50:application/x-old:__NOGLOBS__\n50:application/x-new:*.dat\n");
        var db = MimeDatabase.Load(Env());

        Assert.Equal("application/x-new", db.TypeOfName("a.dat"));
        Assert.Equal("application/x-keep", db.TypeOfName("a.keep"));
    }

    [Fact]
    public void AnAliasIsGivenInItsCanonicalSpelling()
    {
        Globs(System, "50:application/x-pdf:*.pdf\n");
        Write(Path.Combine(System, "mime", "aliases"), "application/x-pdf application/pdf\n");
        var db = MimeDatabase.Load(Env());

        Assert.Equal("application/pdf", db.TypeOfName("a.pdf"));
        Assert.Equal("application/pdf", db.Canonical("application/x-pdf"));
    }

    [Fact]
    public void ATypesAncestors_NearestFirst_TextIsAlwaysPlainText()
    {
        Write(Path.Combine(System, "mime", "subclasses"), """
            text/x-csharp text/x-csrc
            text/x-shellscript application/x-executable
            image/svg+xml application/xml
            """);
        var db = MimeDatabase.Load(Env());

        Assert.Equal(["text/x-csrc", "text/plain", "application/octet-stream"], db.Ancestors("text/x-csharp"));
        Assert.Equal(["application/x-executable", "text/plain", "application/octet-stream"], db.Ancestors("text/x-shellscript"));
        Assert.Equal(["application/xml", "application/octet-stream"], db.Ancestors("image/svg+xml"));
        Assert.Empty(db.Ancestors(MimeDatabase.Directory));
    }

    [Fact]
    public void ANameNoGlobKnowsIsReadInside()
    {
        string F(string name, byte[] bytes) { var p = Path.Combine(_root, name); File.WriteAllBytes(p, bytes); return p; }
        var db = MimeDatabase.Load(Env());

        Assert.Equal("text/plain", db.TypeOf(F("notes", "hello\nwörld\n"u8.ToArray())));
        Assert.Equal("text/plain", db.TypeOf(F("empty", [])));
        Assert.Equal("application/octet-stream", db.TypeOf(F("blob", [1, 2, 0, 3])));
        Assert.Equal("application/x-executable", db.TypeOf(F("prog", [0x7f, (byte)'E', (byte)'L', (byte)'F', 2, 1, 0])));
        Assert.Equal("application/octet-stream", db.TypeOf(F("latin1", [(byte)'a', 0xe9, (byte)'b'])));
        Assert.Equal(MimeDatabase.Directory, db.TypeOf(_root));
    }

    // ── A .desktop file ──────────────────────────────────────────────────

    [Theory]
    [InlineData("gimp %U", new[] { "gimp", "%U" })]
    [InlineData("\"/opt/My App/run\" --x %f", new[] { "/opt/My App/run", "--x", "%f" })]
    [InlineData("sh -c \"echo \\\"hi\\\" \\$HOME \\\\ done\"", new[] { "sh", "-c", "echo \"hi\" $HOME \\ done" })]
    [InlineData("  a   b  ", new[] { "a", "b" })]
    [InlineData("a \"\" b", new[] { "a", "", "b" })]
    public void AnExecLineIsSplitByItsQuotingRules(string exec, string[] words) =>
        Assert.Equal(words, DesktopEntry.SplitExec(exec));

    [Fact]
    public void AnUnclosedQuoteIsNoCommand() => Assert.Null(DesktopEntry.SplitExec("a \"b"));

    private static DesktopEntry Entry(string exec, string extra = "") =>
        DesktopEntry.Parse($"[Desktop Entry]\nType=Application\nName=Viewer\nIcon=viewer\nExec={exec}\n{extra}",
            "/apps/viewer.desktop", "viewer.desktop", null)!;

    [Fact]
    public void AProgramThatTakesAListGetsEveryFileInOneCommand() =>
        Assert.Equal([["viewer", "--new", "/a", "/b"]], Entry("viewer --new %F").CommandLines(["/a", "/b"]));

    [Fact]
    public void AProgramThatTakesOneFileIsStartedOncePerFile() =>
        Assert.Equal([["viewer", "/a"], ["viewer", "/b"]], Entry("viewer %u").CommandLines(["/a", "/b"]));

    [Fact]
    public void AProgramThatTakesNoFilesIsStartedOnce() =>
        Assert.Equal([["viewer"]], Entry("viewer").CommandLines(["/a", "/b"]));

    [Fact]
    public void TheOtherFieldCodesAreFilledIn_AndTheOldOnesDropped() =>
        Assert.Equal(
            [["viewer", "--icon", "viewer", "--title=Viewer", "--from=/apps/viewer.desktop", "100%", "--file=/a"]],
            Entry("viewer %i --title=%c --from=%k 100%% %d %m --file=%f").CommandLines(["/a"]));

    [Fact]
    public void AStringsOwnEscapesComeOffBeforeTheExecQuoting()
    {
        // As written in the file: \s a space, \\ a backslash, which then escapes the $ inside quotes.
        var entry = Entry(@"sh -c ""echo\s\\$0"" %f");

        Assert.Equal([["sh", "-c", "echo $0", "/a"]], entry.CommandLines(["/a"]));
    }

    [Fact]
    public void TheNameIsInThePersonsLanguage_ByTheSpecificationsOrder()
    {
        const string text = "[Desktop Entry]\nName=Files\nName[sv]=Filer\nName[sv_FI]=Filer (Finland)\nName[sr@latin]=Datoteke\nExec=x\n";
        string? NameIn(string? locale) => DesktopEntry.Parse(text, "/x.desktop", "x.desktop", locale)!.Name;

        Assert.Equal("Filer (Finland)", NameIn("sv_FI.UTF-8"));
        Assert.Equal("Filer", NameIn("sv_SE.UTF-8"));
        Assert.Equal("Datoteke", NameIn("sr_RS@latin"));
        Assert.Equal("Files", NameIn("de_DE"));
        Assert.Equal("Files", NameIn(null));
    }

    [Fact]
    public void OnlyTheEntryGroupIsRead_NotItsActions()
    {
        var entry = DesktopEntry.Parse(
            "[Desktop Entry]\nName=Browser\nExec=browser %u\n\n[Desktop Action new-window]\nName=New Window\nExec=browser --new-window\n",
            "/b.desktop", "b.desktop", null)!;

        Assert.Equal("Browser", entry.Name);
        Assert.Equal("browser %u", entry.Exec);
    }

    [Fact]
    public void AListValueSplitsAtItsSemicolons() =>
        Assert.Equal(["text/plain", "a;b", "image/png"], DesktopEntry.SplitList(@"text/plain;a\;b;image/png;"));

    // ── Which programs, in which order ───────────────────────────────────

    [Fact]
    public void TheChosenDefaultComesFirst_ThenAdditions_ThenTheProgramsThatDeclareIt()
    {
        App(System, "zed.desktop", "Name=Zed\nExec=zed %F\nMimeType=text/plain;\n");
        App(System, "alpha.desktop", "Name=Alpha\nExec=alpha %F\nMimeType=text/plain;\n");
        App(System, "kate.desktop", "Name=Kate\nExec=kate %U\nMimeType=text/plain;\nInitialPreference=9\n");
        App(System, "nvim.desktop", "Name=Neovim\nExec=nvim %F\nMimeType=text/x-c;\n");
        App(System, "mine.desktop", "Name=Mine\nExec=mine %F\n");
        MimeApps(Config, "[Default Applications]\ntext/plain=gone.desktop;zed.desktop;\n[Added Associations]\ntext/plain=mine.desktop;\n");
        var apps = Load(Env());

        // zed by choice (gone.desktop isn't installed); mine added; then by preference and name.
        Assert.Equal(["zed.desktop", "mine.desktop", "kate.desktop", "alpha.desktop"], apps.For("text/plain").Select(a => a.Id));
        Assert.Equal("zed.desktop", apps.Default("text/plain")!.Id);
    }

    [Fact]
    public void TheDesktopsOwnListBeatsTheSharedOne_AndTheUsersBeatsTheSystems()
    {
        App(System, "a.desktop", "Name=A\nExec=a %F\nMimeType=image/png;\n");
        App(System, "b.desktop", "Name=B\nExec=b %F\nMimeType=image/png;\n");
        App(System, "c.desktop", "Name=C\nExec=c %F\nMimeType=image/png;\n");
        MimeApps(SystemConfig, "[Default Applications]\nimage/png=c.desktop\n");
        MimeApps(Config, "[Default Applications]\nimage/png=a.desktop\n");
        MimeApps(Config, "[Default Applications]\nimage/png=b.desktop\n", "kde-mimeapps.list");

        Assert.Equal("b.desktop", Load(Env("KDE")).Default("image/png")!.Id);
        Assert.Equal("a.desktop", Load(Env("GNOME")).Default("image/png")!.Id);
        File.Delete(Path.Combine(Config, "mimeapps.list"));
        Assert.Equal("c.desktop", Load(Env("GNOME")).Default("image/png")!.Id);
    }

    [Fact]
    public void ARemovedProgramIsNotOffered_UnlessAMoreImportantListAddsItBack()
    {
        App(System, "a.desktop", "Name=A\nExec=a %F\nMimeType=video/mp4;\n");
        App(System, "b.desktop", "Name=B\nExec=b %F\nMimeType=video/mp4;\n");
        MimeApps(Path.Combine(System, "applications"), "[Removed Associations]\nvideo/mp4=a.desktop;b.desktop;\n");
        MimeApps(Config, "[Added Associations]\nvideo/mp4=b.desktop;\n");

        Assert.Equal(["b.desktop"], Load(Env()).For("video/mp4").Select(a => a.Id));
    }

    [Fact]
    public void HelpersAndOtherDesktopsProgramsAreLeftOut_UnlessChosen()
    {
        App(System, "helper.desktop", "Name=Helper\nExec=helper %f\nMimeType=application/pdf;\nNoDisplay=true\n");
        App(System, "gnome-only.desktop", "Name=G\nExec=g %f\nMimeType=application/pdf;\nOnlyShowIn=GNOME;\n");
        App(System, "not-kde.desktop", "Name=N\nExec=n %f\nMimeType=application/pdf;\nNotShowIn=KDE;\n");
        App(System, "okular.desktop", "Name=Okular\nExec=okular %U\nMimeType=application/pdf;\n");

        Assert.Equal(["okular.desktop"], Load(Env("KDE")).For("application/pdf").Select(a => a.Id));
        Assert.Equal(["gnome-only.desktop", "not-kde.desktop", "okular.desktop"],
            Load(Env("GNOME")).For("application/pdf").Select(a => a.Id));

        MimeApps(Config, "[Default Applications]\napplication/pdf=helper.desktop\n");
        Assert.Equal(["helper.desktop", "okular.desktop"], Load(Env("KDE")).For("application/pdf").Select(a => a.Id));
    }

    [Fact]
    public void TheUsersCopyHidesTheSystems_AndAHiddenOneHidesBoth()
    {
        App(System, "a.desktop", "Name=System A\nExec=a %F\nMimeType=text/plain;\n");
        App(System, "b.desktop", "Name=System B\nExec=b %F\nMimeType=text/plain;\n");
        App(Home, "a.desktop", "Name=My A\nExec=a --mine %F\nMimeType=text/plain;\n");
        App(Home, "b.desktop", "Name=Gone\nExec=b\nHidden=true\n");
        var apps = Load(Env());

        Assert.Equal(["My A"], apps.For("text/plain").Select(a => a.Name));
        Assert.Null(apps.Find("b.desktop"));
    }

    [Fact]
    public void AProgramInASubfolderIsKnownByItsPathWithDashes()
    {
        App(System, Path.Combine("kde4", "okular.desktop"), "Name=Okular\nExec=okular %U\nMimeType=application/pdf;\n");

        Assert.NotNull(Load(Env()).Find("kde4-okular.desktop"));
    }

    [Fact]
    public void AProgramWhoseTryExecIsMissingIsNotInstalled()
    {
        App(System, "a.desktop", "Name=A\nExec=a %F\nTryExec=a-not-here\nMimeType=text/plain;\n");
        App(System, "b.desktop", "Name=B\nExec=b %F\nTryExec=b\nMimeType=text/plain;\n");

        var apps = DesktopApps.Load(Env(), null, which: name => name == "b" ? "/usr/bin/b" : null);

        Assert.Equal(["b.desktop"], apps.For("text/plain").Select(a => a.Id));
    }

    [Fact]
    public void ATypesOwnProgramsComeBeforeThoseForWhatItIsAKindOf_ButNotThoseForAnyData()
    {
        Write(Path.Combine(System, "mime", "subclasses"), "text/x-csharp text/plain\n");
        App(System, "rider.desktop", "Name=Rider\nExec=rider %F\nMimeType=text/x-csharp;\n");
        App(System, "kate.desktop", "Name=Kate\nExec=kate %U\nMimeType=text/plain;\n");
        App(System, "hex.desktop", "Name=Hex\nExec=hex %f\nMimeType=application/octet-stream;\n");
        var apps = Load(Env());

        Assert.Equal(["rider.desktop", "kate.desktop"], apps.For("text/x-csharp").Select(a => a.Id));
        Assert.Equal(["hex.desktop"], apps.For("application/octet-stream").Select(a => a.Id));
    }

    [Fact]
    public void SeveralFilesAreOfferedOnlyWhatOpensThemAll()
    {
        Globs(System, "50:image/png:*.png\n50:image/jpeg:*.jpg\n50:text/plain:*.txt\n");
        App(System, "viewer.desktop", "Name=Viewer\nExec=viewer %F\nMimeType=image/png;image/jpeg;\n");
        App(System, "paint.desktop", "Name=Paint\nExec=paint %F\nMimeType=image/png;\n");
        App(System, "kate.desktop", "Name=Kate\nExec=kate %U\nMimeType=text/plain;\n");
        var apps = Load(Env());

        Assert.Equal(["paint.desktop", "viewer.desktop"], apps.ForFiles(["/a.png", "/b.png"]).Select(a => a.Id));
        Assert.Equal(["viewer.desktop"], apps.ForFiles(["/a.png", "/b.jpg"]).Select(a => a.Id));
        Assert.Empty(apps.ForFiles(["/a.png", "/c.txt"]));
    }

    [Fact]
    public void AChoiceMadeUnderAnAliasCounts()
    {
        Write(Path.Combine(System, "mime", "aliases"), "application/x-pdf application/pdf\n");
        App(System, "a.desktop", "Name=A\nExec=a %F\nMimeType=application/x-pdf;\n");
        App(System, "b.desktop", "Name=B\nExec=b %F\nMimeType=application/pdf;\n");
        MimeApps(Config, "[Default Applications]\napplication/x-pdf=b.desktop\n");

        Assert.Equal(["b.desktop", "a.desktop"], Load(Env()).For("application/pdf").Select(a => a.Id));
    }

    // ── Making one the default ───────────────────────────────────────────

    [Fact]
    public void MakingADefaultPutsItFirst_KeepsWhatWasThereAfter_AndTouchesNothingElse()
    {
        const string before = """
            # mine
            [Added Associations]
            video/mp4=mpv.desktop;
            text/plain=nvim.desktop;

            [Default Applications]
            video/mp4=mpv.desktop;vlc.desktop;
            image/png=gwenview.desktop;

            [Removed Associations]
            video/webm=reel.desktop;other.desktop;
            video/mp4=reel.desktop;
            """;

        var after = DesktopApps.WithDefault(before, "reel.desktop", ["video/mp4", "video/webm"]);

        Assert.Equal("""
            # mine
            [Added Associations]
            video/mp4=reel.desktop;mpv.desktop;
            text/plain=nvim.desktop;
            video/webm=reel.desktop;

            [Default Applications]
            video/mp4=reel.desktop;mpv.desktop;vlc.desktop;
            image/png=gwenview.desktop;
            video/webm=reel.desktop;

            [Removed Associations]
            video/webm=other.desktop;

            """.Replace("\r\n", "\n"), after);
    }

    [Fact]
    public void MakingADefaultInAnEmptyList_WritesBothGroups_AndAgainChangesNothing()
    {
        var once = DesktopApps.WithDefault("", "reel.desktop", ["video/mp4"]);

        Assert.Equal("[Default Applications]\nvideo/mp4=reel.desktop;\n\n[Added Associations]\nvideo/mp4=reel.desktop;\n", once);
        Assert.Equal(once, DesktopApps.WithDefault(once, "reel.desktop", ["video/mp4"]));
    }

    [Fact]
    public void MakeDefault_WinsOverTheDesktopsOwnList_AndIsReadBack()
    {
        App(System, "reel.desktop", "Name=Reel\nExec=reel %f\nMimeType=video/mp4;video/webm;\n");
        App(System, "mpv.desktop", "Name=mpv\nExec=mpv %U\nMimeType=video/mp4;video/webm;\n");
        MimeApps(Config, "[Default Applications]\nvideo/mp4=mpv.desktop\n", "kde-mimeapps.list");
        MimeApps(SystemConfig, "[Default Applications]\nvideo/webm=mpv.desktop\n");
        var apps = Load(Env("KDE"));
        Assert.False(apps.IsDefault("reel.desktop", ["video/mp4", "video/webm"]));

        Assert.Null(apps.MakeDefault("reel.desktop", ["video/mp4", "video/webm"]));

        Assert.True(Load(Env("KDE")).IsDefault("reel.desktop", ["video/mp4", "video/webm"]));
        Assert.Contains("video/mp4=reel.desktop;mpv.desktop;", File.ReadAllText(Path.Combine(Config, "kde-mimeapps.list")));
        Assert.True(File.Exists(Path.Combine(Config, "mimeapps.list")));
        // The system's list is the system's: the person's own list outranks it, so it is left alone.
        Assert.Equal("[Default Applications]\nvideo/webm=mpv.desktop\n", File.ReadAllText(Path.Combine(SystemConfig, "mimeapps.list")));
    }

    [Fact]
    public void RemovingADefault_TakesOnlyThatProgramOut_AndLeavesTheRestAsWritten()
    {
        var before = """
            # mine
            [Added Associations]
            video/mp4=reel.desktop;mpv.desktop;
            video/webm=reel.desktop;
            text/plain=nvim.desktop;

            [Default Applications]
            video/mp4=reel.desktop;mpv.desktop;
            video/webm=reel.desktop;
            image/png=reel.desktop;

            [Removed Associations]
            video/x-matroska=reel.desktop;
            """.Replace("\r\n", "\n");

        var after = DesktopApps.WithoutDefault(before, "reel.desktop", ["video/mp4", "video/webm", "video/x-matroska"]);

        Assert.Equal("""
            # mine
            [Added Associations]
            video/mp4=mpv.desktop;
            text/plain=nvim.desktop;

            [Default Applications]
            video/mp4=mpv.desktop;
            image/png=reel.desktop;

            [Removed Associations]
            video/x-matroska=reel.desktop;

            """.Replace("\r\n", "\n"), after);
        // A list that does not name it is not rewritten, not even to tidy its line endings.
        Assert.Equal("[Default Applications]\r\nvideo/mp4=mpv.desktop\r\n",
            DesktopApps.WithoutDefault("[Default Applications]\r\nvideo/mp4=mpv.desktop\r\n", "reel.desktop", ["video/mp4"]));
        Assert.Equal("", DesktopApps.WithoutDefault("", "reel.desktop", ["video/mp4"]));
    }

    /// <summary>What <see cref="DesktopApps.MakeDefault"/> kept after the program is the choice again
    /// once it is taken out: register, then unregister, and the person's mpv is back.</summary>
    [Fact]
    public void RemoveDefault_UndoesMakeDefault()
    {
        App(System, "reel.desktop", "Name=Reel\nExec=reel %f\nMimeType=video/mp4;video/webm;\n");
        App(System, "mpv.desktop", "Name=mpv\nExec=mpv %U\nMimeType=video/mp4;video/webm;\n");
        MimeApps(Config, "[Default Applications]\nvideo/mp4=mpv.desktop\n", "kde-mimeapps.list");
        Assert.Null(Load(Env("KDE")).MakeDefault("reel.desktop", ["video/mp4", "video/webm"]));

        Assert.Null(Load(Env("KDE")).RemoveDefault("reel.desktop", ["video/mp4", "video/webm"]));

        var apps = Load(Env("KDE"));
        Assert.Equal("mpv.desktop", apps.Default("video/mp4")!.Id);
        Assert.Equal("[Default Applications]\nvideo/mp4=mpv.desktop;\n\n[Added Associations]\n",
            File.ReadAllText(Path.Combine(Config, "kde-mimeapps.list")));
    }

    [Fact]
    public void RemoveDefault_SaysSoWhenTheSystemStillChoosesIt()
    {
        App(System, "reel.desktop", "Name=Reel\nExec=reel %f\nMimeType=video/mp4;\n");
        MimeApps(SystemConfig, "[Default Applications]\nvideo/mp4=reel.desktop\n");

        Assert.Equal("A setting for everyone on this computer still chooses it for video/mp4",
            Load(Env()).RemoveDefault("reel.desktop", ["video/mp4"]));
    }

    [Fact]
    public void AProgramThatIsNotInstalledCannotBeMadeTheDefault()
    {
        Assert.Equal("reel.desktop is not installed", Load(Env()).MakeDefault("reel.desktop", ["video/mp4"]));
        Assert.False(File.Exists(Path.Combine(Config, "mimeapps.list")));
    }

    // ── Starting one ─────────────────────────────────────────────────────

    [UnixFact]
    public void LaunchingRunsTheCommandInTheFilesFolder_WithTheToken()
    {
        var file = Path.Combine(_root, "in.txt");
        File.WriteAllText(file, "x");
        // The command writes its folder and its token next to the file it was given.
        var entry = Entry(@"sh -c ""{ pwd; printf %%s \\""\\$XDG_ACTIVATION_TOKEN\\""; } > \\""\\$0.out\\"""" %f");

        Assert.Null(entry.Launch([file], "token-1"));

        var output = file + ".out";
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!(File.Exists(output) && File.ReadAllText(output).EndsWith("token-1", StringComparison.Ordinal)) && DateTime.UtcNow < until)
            Thread.Sleep(20);
        Assert.Equal($"{_root}\ntoken-1", File.ReadAllText(output));
    }

    [UnixFact]
    public void AProgramThatIsNotThereSaysSo() =>
        Assert.StartsWith("Couldn't start Viewer", Entry("hultui-no-such-program-x %f").Launch(["/a"]));
}

/// <summary>A test that needs a Unix shell.</summary>
internal sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "needs a Unix shell";
    }
}
