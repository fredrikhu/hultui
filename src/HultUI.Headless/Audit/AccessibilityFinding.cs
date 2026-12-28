using HultUI.Core.Elements;

namespace HultUI.Headless;

/// <summary>What <see cref="HeadlessWindow.AuditAccessibility"/> checks, each with its WCAG 2.2
/// criterion.</summary>
public enum AccessibilityRule
{
    /// <summary>A control or a picture without a name, or a dropdown or picker named only by what is
    /// chosen in it (4.1.2, 1.1.1).</summary>
    Name,
    /// <summary>A control whose name leaves out the text it shows, which someone who speaks to the
    /// computer says (2.5.3).</summary>
    LabelInName,
    /// <summary>Text under 4.5 to 1, or 3 to 1 from 24 px (18.66 px in bold) (1.4.3).</summary>
    TextContrast,
    /// <summary>A field's outline, a control's mark or an icon under 3 to 1 (1.4.11).</summary>
    ControlContrast,
    /// <summary>A pointer target under 24 by 24 px with another target too close (2.5.8).</summary>
    TargetSize,
    /// <summary>Something the mouse can do and the keyboard cannot (2.1.1).</summary>
    Keyboard,
    /// <summary>A window with no title, or the framework's own (2.4.2).</summary>
    WindowTitle,
}

/// <summary>One thing <see cref="HeadlessWindow.AuditAccessibility"/> found.</summary>
/// <param name="Rule">The rule that is broken.</param>
/// <param name="Element">The element it is about, or, for a list's row or a part of a drawing, the
/// element that owns it.</param>
/// <param name="Message">What is wrong, with which element, and what to do.</param>
/// <param name="Measured">The contrast, or the shorter side in px, where the rule measures one.</param>
/// <param name="Limit">What <paramref name="Measured"/> has to reach.</param>
public sealed record AccessibilityFinding(
    AccessibilityRule Rule, Element Element, string Message, double? Measured = null, double? Limit = null)
{
    /// <summary>The rule and the message: what a failed <c>Assert.Empty</c> prints.</summary>
    public override string ToString() => $"{Rule}: {Message}";
}

/// <summary>
/// Leaves something out of <see cref="HeadlessWindow.AuditAccessibility"/>: a rule, an element with all
/// that is in it, or one rule for one element.
/// <code>
/// window.AuditAccessibility(
///     new AuditExemption("a logo: WCAG leaves logotypes out")
///     { Rule = AccessibilityRule.TextContrast, Element = e =&gt; e.AutomationId == "logo" });
/// </code>
/// </summary>
public sealed class AuditExemption
{
    /// <param name="reason">Why it is right to leave out, for whoever reads the test next.</param>
    public AuditExemption(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    /// <summary>Why it is left out.</summary>
    public string Reason { get; }

    /// <summary>The rule left out. Null, the default: all of them.</summary>
    public AccessibilityRule? Rule { get; init; }

    /// <summary>Which elements are left out, each with what is inside it. Null, the default: all.</summary>
    public Func<Element, bool>? Element { get; init; }

    internal bool Covers(AccessibilityFinding finding)
    {
        if (Rule is { } rule && rule != finding.Rule) return false;
        if (Element is not { } matches) return true;
        for (var e = finding.Element; e is not null; e = e.Parent)
            if (matches(e)) return true;
        return false;
    }
}
