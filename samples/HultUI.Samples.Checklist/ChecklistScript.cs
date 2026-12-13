using System.Globalization;
using HultUI;

namespace ChecklistSample;

/// <summary>
/// Words that drive the app from a script, for the device checks: the desktop's <c>--run</c>, and
/// Android's <c>-e run "…"</c> (Debug builds). Each word is a step, in order:
/// <list type="bullet">
/// <item><c>reset</c>: the seed list, every reminder cancelled and planned again</item>
/// <item><c>add TEXT [HH:mm]</c>: an item; an underscore in TEXT is a space</item>
/// <item><c>done ID</c>, <c>undo ID</c>: tick or untick an item</item>
/// <item><c>remind ID [SECONDS]</c>: show the item's reminder now, or after SECONDS</item>
/// <item><c>quiet</c>: cancel every reminder, shown or scheduled (the list stays)</item>
/// <item><c>pin</c>: ask the launcher to add the widget (Android)</item>
/// <item><c>list</c>: write the list to the log</item>
/// </list>
/// </summary>
public static class ChecklistScript
{
    /// <summary>Runs the words; false at the first one it can't run, after logging why.</summary>
    public static bool Run(IReadOnlyList<string> words, ChecklistActions actions)
    {
        for (int i = 0; i < words.Count; i++)
        {
            string word = words[i];
            string? Next() => i + 1 < words.Count ? words[++i] : null;
            bool HasNext(Func<string, bool> test) => i + 1 < words.Count && test(words[i + 1]);
            switch (word)
            {
                case "reset":
                    actions.Reset();
                    break;
                case "add":
                {
                    if (Next() is not { } text) return Fail("add needs the item's text");
                    TimeOnly? time = null;
                    if (HasNext(w => TimeOnly.TryParseExact(w, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
                        time = TimeOnly.ParseExact(Next()!, "HH:mm", CultureInfo.InvariantCulture);
                    actions.Add(text.Replace('_', ' '), time);
                    break;
                }
                case "done" or "undo":
                {
                    if (Next() is not { } id) return Fail($"{word} needs an item's id");
                    if (!actions.SetDone(id, word == "done", "the script")) return false;
                    break;
                }
                case "remind":
                {
                    if (Next() is not { } id) return Fail("remind needs an item's id");
                    TimeSpan? after = null;
                    if (HasNext(w => int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
                        after = TimeSpan.FromSeconds(int.Parse(Next()!, CultureInfo.InvariantCulture));
                    if (!actions.Remind(id, after)) return false;
                    break;
                }
                case "quiet":
                    actions.Notifier.CancelAll();
                    ChecklistLog.Write("script: every reminder cancelled");
                    break;
                case "pin":
                    ChecklistLog.Write($"script: RequestPin {Widgets.RequestPin<TodayWidget>()}");
                    break;
                case "list":
                    foreach (var item in actions.Items)
                        ChecklistLog.Write($"list: {item.Id} {(item.Done ? "[x]" : "[ ]")} {item.Label}");
                    break;
                default:
                    return Fail($"a word the script doesn't know: \"{word}\"");
            }
        }
        return true;
    }

    private static bool Fail(string why)
    {
        ChecklistLog.Write("script: " + why);
        return false;
    }
}
