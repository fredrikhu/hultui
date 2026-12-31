using System.Globalization;

namespace HultUI.Core.Spelling;

/// <summary>Which of a machine's dictionaries serve a language.</summary>
internal static class SpellingLanguages
{
    /// <summary>
    /// The dictionaries among <paramref name="available"/> for the language <paramref name="tag"/>: its own when it
    /// names a region that has one. For another region (English in Sweden), or none named, the language's:
    /// the one with no region, or else its main region's. English and Portuguese are written in two ways, so there it is
    /// both of those: whoever writes "colour" in Sweden is as right as who writes "color".
    /// </summary>
    public static IReadOnlyList<string> For(string tag, IReadOnlyList<string> available)
    {
        tag = tag.Replace('_', '-');
        var (language, script, region) = Parts(tag);
        if (language.Length == 0) return [];
        if (region is not null && Find(tag) is { } own) return [own];

        var regions = new List<string>();
        foreach (var a in available)
        {
            var parts = Parts(a);
            if (parts.Region is not null && Same(parts.Language, language)
                && (script is null || parts.Script is null || Same(parts.Script, script))) regions.Add(a);
        }
        // Before a plain "en", which Aspell has and which is American.
        var main = new List<string>();
        foreach (var each in TwoWays(language))
            if (regions.Find(r => Same(Parts(r).Region, each)) is { } found) main.Add(found);
        if (main.Count > 0) return main;

        if (Find(script is null ? language : language + "-" + script) is { } plain) return [plain];
        if (regions.Count == 0) return [];
        return [regions.Find(r => Same(Parts(r).Region, MainRegion(language))) ?? regions[0]];

        string? Find(string wanted)
        {
            foreach (var a in available)
                if (Same(a, wanted)) return a;
            return null;
        }
    }

    /// <summary>The dictionaries for several languages, each once, in the languages' order.</summary>
    public static IReadOnlyList<string> ForAll(IEnumerable<string> tags, IReadOnlyList<string> available)
    {
        var all = new List<string>();
        foreach (var tag in tags)
            foreach (var found in For(tag, available))
                if (!all.Contains(found)) all.Add(found);
        return all;
    }

    private static string[] TwoWays(string language) =>
        Same(language, "en") ? ["US", "GB"] : Same(language, "pt") ? ["BR", "PT"] : [];

    private static string? MainRegion(string language)
    {
        try
        {
            return Parts(CultureInfo.CreateSpecificCulture(language).Name).Region;
        }
        catch (CultureNotFoundException)
        {
            return null;   // a language .NET has no culture for, or an app published with invariant globalization
        }
    }

    // "sr-Latn-RS": what follows the language is a script when it has four letters, a region when it has two
    // or is three digits ("es-419").
    private static (string Language, string? Script, string? Region) Parts(string tag)
    {
        var parts = tag.Split('-');
        string? script = null, region = null;
        for (int i = 1; i < parts.Length; i++)
        {
            if (parts[i].Length == 4 && script is null && region is null) script = parts[i];
            else if (parts[i].Length is 2 or 3 && region is null) region = parts[i];
        }
        return (parts[0], script, region);
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
