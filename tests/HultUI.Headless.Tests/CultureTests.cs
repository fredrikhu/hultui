using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Testing;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Number and time fields write and read as the user's culture does (plan 25, step 1.3c): its decimal
/// separator and minus, its twelve or twenty-four hours, and AM and PM on the side it has them.
/// </summary>
[UseCulture("")]
public sealed class CultureTests
{
    private static void Current(string culture) => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);

    private static T Show<T>(HeadlessSession session, T field) where T : Element
    {
        session.Window.SetRoot(Box.New().Padding(new Thickness(40)).Children(field));
        session.PumpFrame();
        field.Focus();
        return field;
    }

    // ── Numbers ──

    [Theory]
    [InlineData("en-US", 1.5, "1.5")]
    [InlineData("sv-SE", 1.5, "1,5")]
    [InlineData("sv-SE", -1.5, "\u22121,5")]
    [InlineData("de-DE", 1234.5, "1234,5")]   // no thousands separator: it is a field to type in
    [InlineData("fa-IR", 1.5, "1\u066b5")]
    public void ANumberField_WritesAsTheCurrentCultureDoes(string culture, double value, string shown)
    {
        Current(culture);
        Assert.Equal(shown, NumericUpDown.New(value, -5000, 5000, 0.5).DisplayText);
        Assert.Equal(value.ToString("F1", CultureInfo.InvariantCulture),
            NumericUpDown.New(value, -5000, 5000, 0.5).Culture(CultureInfo.InvariantCulture).DisplayText);
    }

    /// <summary>What was typed, what the field shows of it, and the number it is. A point and a comma are
    /// the decimal separator everywhere.</summary>
    [Theory]
    [InlineData("en-US", "2.5", "2.5", 2.5)]
    [InlineData("en-US", "2,5", "2.5", 2.5)]
    [InlineData("sv-SE", "2,5", "2,5", 2.5)]
    [InlineData("sv-SE", "2.5", "2,5", 2.5)]
    [InlineData("sv-SE", "-2,5", "\u22122,5", -2.5)]
    [InlineData("de-DE", "1.5", "1,5", 1.5)]           // not 15: its point is for thousands
    [InlineData("fa-IR", "2.5", "2\u066b5", 2.5)]
    [InlineData("fa-IR", "\u06f2\u066b\u06f5", "2\u066b5", 2.5)]   // a Persian keyboard's own digits
    [InlineData("he-IL", "-3", "\u200e-3", -3)]        // a direction mark before the minus
    [InlineData("en-US", "2 kg", "2", 2)]
    public void WhatIsTyped_IsReadInTheCulture(string culture, string typed, string shown, double value)
    {
        Current(culture);
        using var session = HeadlessSession.Create();
        var field = Show(session, NumericUpDown.New(0, -100, 100, 0.5));

        session.Window.TypeText(typed);
        Assert.Equal(shown, field.DisplayText);
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal(value, field.Value);
    }

    /// <summary>Backspace edits the number as it is shown, and a minus goes whole: what is left of a
    /// Hebrew one would be a mark nobody sees, and a number that does not parse.</summary>
    [Theory]
    [InlineData("sv-SE", 1.5, 1, "1,", 1)]
    [InlineData("he-IL", -3.0, 4, "", 7)]
    public void Backspace_EditsTheNumberAsShown(string culture, double from, int times, string left, double after)
    {
        Current(culture);
        using var session = HeadlessSession.Create();
        var field = Show(session, NumericUpDown.New(from, -100, 100, 0.5));

        for (int i = 0; i < times; i++) session.Window.PressKey(KeyCode.Backspace);
        Assert.Equal(left, field.DisplayText);
        if (left.Length == 0) session.Window.TypeText("7");
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal(after, field.Value);
    }

    /// <summary>An app that writes its numbers with a point still has them read, in a culture with a comma.</summary>
    [Fact]
    public void AnAppsOwnFormat_IsReadBack()
    {
        Current("sv-SE");
        using var session = HeadlessSession.Create();
        var field = Show(session, NumericUpDown.New(12.25, 0, 100, 0.25).Format(v => v.ToString("0.00", CultureInfo.InvariantCulture)));

        session.Window.PressKey(KeyCode.Backspace);
        Assert.Equal("12.2", field.DisplayText);
        session.Window.PressKey(KeyCode.Backspace);
        session.Window.TypeText("5");
        session.Window.PressKey(KeyCode.Enter);
        Assert.Equal(12.5, field.Value);
    }

    // ── Times ──

    [Theory]
    [InlineData("en-US", "02:30 PM")]
    [InlineData("en-GB", "14:30")]
    [InlineData("sv-SE", "14:30")]
    [InlineData("fr-CA", "14:30")]      // "HH 'h' mm": the h is a word, not twelve hours
    [InlineData("da-DK", "14.30")]
    [InlineData("ko-KR", "오후 02:30")]
    [InlineData("", "14:30")]
    public void ATimeField_HasTheCulturesClock(string culture, string shown)
    {
        Current(culture);
        Assert.Equal(shown, TimePicker.New(new TimeOnly(14, 30)).DisplayText);
        Assert.Equal("14:30", new TimePickerElement { Value = new TimeOnly(14, 30), Culture = CultureInfo.InvariantCulture }.DisplayText);
    }

    /// <summary>What the app says about the hours wins over the culture, both ways.</summary>
    [Fact]
    public void TheAppsChoiceOfHours_Wins()
    {
        var us = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("14:30", new TimePickerElement { Value = new TimeOnly(14, 30), Culture = us, Use12Hour = false }.DisplayText);
        Assert.Equal("02:30 em", new TimePickerElement { Value = new TimeOnly(14, 30), Culture = CultureInfo.GetCultureInfo("sv-SE"), Use12Hour = true }.DisplayText);
    }

    /// <summary>Where AM/PM goes first, the keyboard still starts at the hour, and the arrows and the
    /// pointer go by what is where.</summary>
    [Fact]
    public void WithTheHalfOfTheDayFirst_TypingStartsAtTheHour_AndTheSegmentsAreWhereTheyShow()
    {
        Current("ko-KR");
        using var session = HeadlessSession.Create();
        var picker = Show(session, TimePicker.New(new TimeOnly(9, 0)));

        Assert.Equal(TimePickerElement.Segment.Hour, picker.ActiveSegment);
        foreach (var digit in new[] { KeyCode.Digit0, KeyCode.Digit7, KeyCode.Digit4, KeyCode.Digit5 }) session.Window.PressKey(digit);
        Assert.Equal(new TimeOnly(7, 45), picker.Value);
        Assert.Equal(TimePickerElement.Segment.Minute, picker.ActiveSegment);

        session.Window.PressKey(KeyCode.Left);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(TimePickerElement.Segment.Meridiem, picker.ActiveSegment);
        session.Window.PressKey(KeyCode.Up);
        Assert.Equal("오후 07:45", picker.DisplayText);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(TimePickerElement.Segment.Meridiem, picker.ActiveSegment);

        var box = picker.Layout.AbsoluteBorderBox;
        session.Window.Click(box.Right - 4, box.Y + box.Height / 2);
        Assert.Equal(TimePickerElement.Segment.Minute, picker.ActiveSegment);
        session.Window.Click(box.X + 4, box.Y + box.Height / 2);
        Assert.Equal(TimePickerElement.Segment.Meridiem, picker.ActiveSegment);
    }

    /// <summary>A field that goes to 24 hours while the keyboard is on its AM/PM: it is on the last
    /// segment there is, and the arrows go on from there.</summary>
    [Fact]
    public void ASegmentThatGoesAway_LeavesTheKeyboardOnTheLastOne()
    {
        using var session = HeadlessSession.Create();
        var picker = Show(session, new TimePickerElement { Value = new TimeOnly(9, 30), Culture = CultureInfo.GetCultureInfo("en-US") });
        picker.FocusSegment(TimePickerElement.Segment.Meridiem);
        Assert.Equal(TimePickerElement.Segment.Meridiem, picker.ActiveSegment);

        picker.Culture = CultureInfo.GetCultureInfo("sv-SE");
        Assert.Equal(TimePickerElement.Segment.Minute, picker.ActiveSegment);
        session.Window.PressKey(KeyCode.Up);
        Assert.Equal(new TimeOnly(9, 31), picker.Value);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(TimePickerElement.Segment.Hour, picker.ActiveSegment);
    }

    // ── While the app runs ──

    /// <summary>
    /// The app sets another culture and tells of it with <see cref="Strings.Use"/>: fields that are on
    /// screen, and that no component makes again, follow, are laid out for it, and say so to a reader. One
    /// the app gave a culture keeps it.
    /// </summary>
    [Fact]
    public void FieldsOnScreen_FollowTheCulture_AndAPinnedOneDoesNot()
    {
        Current("en-US");
        using var session = HeadlessSession.Create(900, 700);
        var number = NumericUpDown.New(1.5, 0, 10, 0.5);
        var time = TimePicker.New(new TimeOnly(14, 30));
        var date = DatePicker.New(new DateOnly(2026, 12, 24));
        var calendar = MonthCalendar.New(new DateOnly(2026, 12, 24));
        var pinned = NumericUpDown.New(1.5, 0, 10, 0.5).Culture(CultureInfo.GetCultureInfo("en-US"));
        session.Window.SetRoot(Flex.Column(gap: 8).AlignItems(Core.Layout.AlignItems.FlexStart).Children(number, time, date, calendar, pinned));
        var bridge = session.Window.InstallAccessibilityBridge();
        AccessibilityClients.Force = true;
        try
        {
            session.PumpFrames(2);
            float wide = time.Layout.AbsoluteBorderBox.Width;
            Assert.Equal(("1.5", "02:30 PM", "12/24/2026", DayOfWeek.Sunday), (number.DisplayText, time.DisplayText, date.DisplayText, calendar.FirstDayOfWeek));

            Current("sv-SE");
            Strings.Use(new HultUIStrings());
            session.PumpFrames(2);

            Assert.Equal(("1,5", "14:30", "2026-12-24", DayOfWeek.Monday), (number.DisplayText, time.DisplayText, date.DisplayText, calendar.FirstDayOfWeek));
            Assert.Equal("1.5", pinned.DisplayText);
            Assert.True(time.Layout.AbsoluteBorderBox.Width < wide, "the field kept the room of its AM/PM");
            var values = Walk(bridge.CurrentTree!).Select(n => n.Value).ToList();
            Assert.Contains("1,5", values);
            Assert.Contains("14:30", values);
            Assert.Contains("2026-12-24", values);
        }
        finally { AccessibilityClients.Force = null; }

        static IEnumerable<AccessibilityNode> Walk(AccessibilityNode n) => n.Children.SelectMany(Walk).Prepend(n);
    }

    /// <summary>The first day of the week is the control's culture's, not the machine's, unless the app says one.</summary>
    [Fact]
    public void ACalendarsWeek_StartsAsItsCultureDoes()
    {
        Current("en-US");
        var (sv, us) = (CultureInfo.GetCultureInfo("sv-SE"), CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(DayOfWeek.Monday, new CalendarElement { Culture = sv }.FirstDayOfWeek);
        Assert.Equal(DayOfWeek.Monday, new DatePickerElement { Culture = sv }.FirstDayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, new CalendarElement().FirstDayOfWeek);
        Assert.Equal(DayOfWeek.Saturday, new CalendarElement { Culture = us, FirstDayOfWeek = DayOfWeek.Saturday }.FirstDayOfWeek);
    }

    /// <summary>A rebuild that gives a field another culture changes the one on screen.</summary>
    [Fact]
    public void ARebuildsCulture_ReachesTheFieldOnScreen()
    {
        var number = NumericUpDown.New(1.5, 0, 10, 0.5);
        var time = TimePicker.New(new TimeOnly(14, 30));
        var us = CultureInfo.GetCultureInfo("en-US");
        var sv = CultureInfo.GetCultureInfo("sv-SE");

        number.PatchFrom(NumericUpDown.New(1.5, 0, 10, 0.5).Culture(sv));
        time.PatchFrom(new TimePickerElement { Value = new TimeOnly(14, 30), Culture = us });
        Assert.Equal(("1,5", "02:30 PM"), (number.DisplayText, time.DisplayText));

        number.PatchFrom(NumericUpDown.New(1.5, 0, 10, 0.5));
        time.PatchFrom(TimePicker.New(new TimeOnly(14, 30)));
        Assert.Equal(("1.5", "14:30"), (number.DisplayText, time.DisplayText));
    }
}
