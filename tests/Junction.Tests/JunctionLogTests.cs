using Junction.Git;
using Xunit;

namespace Junction.Tests;

/// <summary>What Junction's log leaves out: what a person wrote, and where a remote is. The file is
/// there to be passed on when something is slow.</summary>
public class JunctionLogTests
{
    [Theory]
    [InlineData("commit|-m|The secret plan\n\nin two parts", "commit -m …")]
    [InlineData("commit|-S|-m|The secret plan", "commit -S -m …")]
    [InlineData("commit|--amend|-m|The secret plan", "commit --amend -m …")]
    [InlineData("tag|-a|v1|-m|The secret plan|abc123", "tag -a v1 -m … abc123")]
    [InlineData("stash|push|--include-untracked|-m|The secret plan", "stash push --include-untracked -m …")]
    [InlineData("clone|/srv/git/secret.git|work", "clone … work")]
    [InlineData("remote|add|origin|/srv/git/secret.git", "remote add origin …")]
    [InlineData("remote|set-url|origin|host:secret.git", "remote set-url origin …")]
    [InlineData("fetch|https://user:token@git.example.com/a.git|main", "fetch <address> main")]
    [InlineData("log|--all|-Ssecret words|--author=Someone", "log --all -S… --author=…")]
    [InlineData("log|-Gsecret|main", "log -G… main")]
    public void ACommandIsLoggedWithoutWhatWasWrittenOrWhereItGoes(string args, string said) =>
        Assert.Equal(said, GitProcess.CommandText(args.Split('|')));

    /// <summary>The rest is what tells one slow command from another, and stays: -m of these is no message.</summary>
    [Theory]
    [InlineData("-c diff.autoRefreshIndex=false diff --cached -- src/a.cs")]
    [InlineData("diff-tree --no-commit-id -r --numstat -M -m --first-parent --root abc123")]
    [InlineData("branch -m old new")]
    [InlineData("log --ignore-missing origin/feature main@{upstream} stash@{0}")]
    [InlineData("status --porcelain=v2 -uall")]
    [InlineData("remote remove origin")]
    [InlineData("fetch origin refs/heads/a:refs/remotes/origin/a")]
    [InlineData("show HEAD:src/a.cs")]
    public void TheRestOfACommandIsLoggedAsItRan(string command) =>
        Assert.Equal(command, GitProcess.CommandText(command.Split(' ')));

    [Theory]
    [InlineData("fatal: unable to access 'https://git.example.com/team/a.git/': timed out", "fatal: unable to access '<address>': timed out")]
    [InlineData("git@git.example.com: Permission denied (publickey).", "<address> Permission denied (publickey).")]
    [InlineData("To git@git.example.com:team/a.git was rejected", "To <address> was rejected")]
    [InlineData("ssh://git@git.example.com:2222/a.git", "<address>")]
    [InlineData(@"load LoadHistory [C:\src\app] refused after 12 ms", @"load LoadHistory [C:\src\app] refused after 12 ms")]
    [InlineData("HEAD@{1}: checkout: moving from main", "HEAD@{1}: checkout: moving from main")]
    public void EveryLineLosesItsAddresses(string line, string written) =>
        Assert.Equal(written, JunctionLog.WithoutAddresses(line));

    /// <summary>The errors that reach the log carry the command too: a refused load's line, a crash's.</summary>
    [Fact]
    public void AnErrorSaysNoMoreThanTheLog()
    {
        var error = new GitCommandException(["log", "-Ssecret", "main"], new GitResult(128, "", "fatal: bad revision 'main'\n"));
        Assert.Equal("git log -S… main failed (128): fatal: bad revision 'main'", error.Message);
        Assert.DoesNotContain("secret", error.ToString());
    }
}
