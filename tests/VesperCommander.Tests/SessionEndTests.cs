using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>Windows signing out or shutting down while files are on their way: it waits for a copy that runs,
/// and asks the user about one that waits for them. It ended the copy in the middle.</summary>
public class SessionEndTests
{
    [Fact]
    public void ShuttingDown_WaitsForACopy_AndAsksAboutAPausedOne()
    {
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < 3; i++) t.WriteLeft($"f{i}.txt", "x");
        t.WriteRight("other.txt", "x");
        t.Open();
        Assert.False(t.Session.AskToEndSession().IsWaiting);
        t.Session.CancelSessionEnd();

        var opType = typeof(CommanderApp).GetNestedType("TransferOp", BindingFlags.NonPublic)!;
        var op = Activator.CreateInstance(opType, t.Rows('L').Where(e => !e.IsParent).ToList())!;
        opType.GetField("DestDir")!.SetValue(op, t.Right);
        t.SetField("_op", op);

        var answer = t.Session.AskToEndSession();
        t.Session.PumpFrame();
        Assert.True(answer.IsWaiting);
        Assert.Equal("Copying 3 items.", answer.Reason);
        t.SetField("_op", null);
        t.Session.PumpUntil(() => !answer.IsWaiting, TimeSpan.FromSeconds(30));
        Assert.False(answer.IsBlocked);
        t.Session.CancelSessionEnd();

        opType.GetField("Paused")!.SetValue(op, true);
        t.SetField("_op", op);
        answer = t.Session.AskToEndSession();
        Assert.True(answer.IsBlocked);
        Assert.Equal("Copying 3 items: paused.", answer.Reason);
        t.SetField("_op", null);
    }
}
