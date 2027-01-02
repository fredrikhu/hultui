using System.Reflection;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Headless;
using Junction.Git;
using Junction.GitLab;
using Junction.Tests.GitLab;
using Xunit;

namespace Junction.Tests;

/// <summary>Junction's choices of two or three are the framework's segmented switch: reached by Tab, changed by the
/// arrow keys, and a group of radio buttons with the option's name to a screen reader. They were boxes that took
/// clicks, which the keyboard did not reach.</summary>
public class OptionSwitchTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [Fact]
    public void AnOption_IsChosenByTheMouse_AndByTheKeys()
    {
        Hosted((session, app, settings) =>
        {
            app.OpenOptions(OptionsSection.General);
            session.PumpFrames(3);
            var pull = Switch(session, "Pull strategy");
            Assert.Equal((int)settings.Git.PullStrategy, pull.SelectedIndex);

            session.Window.Click(pull.Children[1]);
            session.PumpFrames(3);
            Assert.Equal(PullStrategy.Rebase, settings.Git.PullStrategy);
            session.Window.PressKey(KeyCode.Right);
            session.PumpFrames(3);
            Assert.Equal((PullStrategy)2, settings.Git.PullStrategy);
            // The pane was built again, and the keyboard is where it was.
            Assert.Same(pull, Switch(session, "Pull strategy"));
            Assert.Same(pull.Children[2], session.Window.Window.FocusedElement);

            var group = session.Window.FindByRole(AccessibilityRole.Group, "Pull strategy")!.Node;
            Assert.Equal([("Merge", false), ("Rebase", false), ("Fast-forward only", true)], group.Children.Select(c => (c.Name!, c.IsSelected == true)));
        });
    }

    [Fact]
    public void WhereToCloneFrom_IsChosenByTheKeys()
    {
        Hosted((session, app, _) =>
        {
            typeof(JunctionApp).GetMethods(Any).Single(m => m.Name == "OpenCloneRepo").Invoke(app, []);
            session.PumpFrames(3);
            var source = Switch(session, "Clone source");
            Assert.Equal(0, source.SelectedIndex);
            Assert.True(Says(session, "Remote URL"));
            source.Children[0].Focus();
            session.Window.PressKey(KeyCode.Right);
            session.PumpFrames(3);
            Assert.Equal(1, source.SelectedIndex);
            Assert.False(Says(session, "Remote URL"));
            Assert.True(Says(session, "Project"));
            Assert.Same(source.Children[1], session.Window.Window.FocusedElement);
        });
    }

    private static Element Root(HeadlessSession session) =>
        (Element)typeof(HultUI.Window).GetField("_root", Any)!.GetValue(session.Window.Window)!;
    private static SegmentedElement Switch(HeadlessSession session, string name) =>
        LayoutProbe.Descendants<SegmentedElement>(Root(session), e => e.AccessibleName == name).Single();
    private static bool Says(HeadlessSession session, string text) =>
        LayoutProbe.Descendants<TextElement>(Root(session), t => t.Content == text).Any();

    private static void Hosted(Action<HeadlessSession, JunctionApp, JunctionSettingsData> body)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        var store = new InMemoryCredentialStore();
        store.Write(GitLabAccounts.Service("gitlab.com"), GitLabAccounts.TokenAccount, "glpat-test");
        var settings = new JunctionSettingsData
        {
            RepositoryPaths = [repo.Path],
            ActiveRepoPath = repo.Path,
            Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path] }],
            ActiveWorkspaceId = "w1",
        };
        settings.GitLabAccounts.Add(new GitLabAccountData
        {
            Host = "gitlab.com", WebBaseUrl = "https://gitlab.com", UserId = 42, Username = "dosei", Name = "Dana Osei",
            Kind = GitLabTokenKind.Pat, Scopes = ["api"], ExpiresAt = DateTimeOffset.UtcNow.AddDays(200),
        });
        using var session = HeadlessSession.Create(1400, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, settings, credentialStore: store, gitLabHandler: _ => new FakeGitLabHandler());
            session.Application.SetRoot(app.Mount());
            session.PumpFrames(3);
            body(session, app, settings);
        }
        finally { app?.Dispose(); }
    }
}
