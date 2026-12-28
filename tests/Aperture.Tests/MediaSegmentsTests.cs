using Aperture.Core;
using Aperture.Core.Downloads;
using Aperture.Core.Testing;
using System.Text.Json;
using Xunit;

namespace Aperture.Tests;

/// <summary>Where the intro and the credits are: what a server marks, and what chapters' names say
/// (<see cref="MediaSegments"/>).</summary>
public sealed class MediaSegmentsTests
{
    private static readonly TimeSpan Length = TimeSpan.FromMinutes(24);

    private static MediaChapter Chapter(double seconds, string name) => new(TimeSpan.FromSeconds(seconds), name, null);

    private static MediaSegment Segment(SegmentKind kind, double from, double to) =>
        new(kind, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(to));

    [Fact]
    public void AnEpisodesChapters_NameItsRecapIntroCreditsAndPreview()
    {
        var found = MediaSegments.FromChapters(
        [
            Chapter(0, "Recap"), Chapter(40, "Prologue"), Chapter(100, "Opening"), Chapter(190, "Part A"),
            Chapter(700, "Part B"), Chapter(1300, "Ending"), Chapter(1390, "Epilogue"), Chapter(1410, "Preview"),
        ], Length, MediaKind.Episode);

        Assert.Equal(
        [
            Segment(SegmentKind.Recap, 0, 40), Segment(SegmentKind.Intro, 100, 190),
            Segment(SegmentKind.Credits, 1300, 1390), Segment(SegmentKind.Preview, 1410, 1440),
        ], found);
    }

    [Theory]
    [InlineData("OP", SegmentKind.Intro)]
    [InlineData("opening credits", SegmentKind.Intro)]
    [InlineData("2. Opening Credits", SegmentKind.Intro)]
    [InlineData("Opening 2", SegmentKind.Intro)]
    [InlineData("  Title Sequence ", SegmentKind.Intro)]
    [InlineData("ED", SegmentKind.Credits)]
    [InlineData("12. End Credits", SegmentKind.Credits)]
    [InlineData("Outro", SegmentKind.Credits)]
    [InlineData("Next Episode Preview", SegmentKind.Preview)]
    [InlineData("Previously On", SegmentKind.Recap)]
    public void AName_IsReadWithoutItsNumberAndItsCase(string name, SegmentKind kind)
    {
        var found = Assert.Single(MediaSegments.FromChapters([Chapter(0, "Part A"), Chapter(1200, name), Chapter(1290, "Part B")],
            Length, MediaKind.Episode));
        Assert.Equal(kind, found.Kind);
    }

    [Theory]
    [InlineData("Chapter 1")]
    [InlineData("The Opening of the Harbour")]
    [InlineData("Avant-title")]
    [InlineData("Epilogue")]
    [InlineData("End")]
    [InlineData("7")]
    [InlineData("")]
    public void AnyOtherName_SaysNothing(string name) =>
        Assert.Empty(MediaSegments.FromChapters([Chapter(0, "Part A"), Chapter(1200, name), Chapter(1290, "Part B")], Length, MediaKind.Episode));

    [Fact]
    public void AnIntroAsLongAsTheEpisode_IsNotOne() =>
        Assert.Empty(MediaSegments.FromChapters([Chapter(0, "Intro"), Chapter(1347, "Outro")], TimeSpan.FromSeconds(1350), MediaKind.Episode));

    [Fact]
    public void CreditsAtTheStart_AreNotTheOnesAtTheEnd() =>
        Assert.Empty(MediaSegments.FromChapters([Chapter(0, "Credits"), Chapter(60, "Part A")], Length, MediaKind.Episode));

    [Fact]
    public void AFilmsEnding_IsItsLastAct_AndItsEndCreditsAreItsCredits()
    {
        var length = TimeSpan.FromMinutes(100);
        Assert.Equal([Segment(SegmentKind.Credits, 5500, 6000)], MediaSegments.FromChapters(
            [Chapter(0, "Departure"), Chapter(5300, "Ending"), Chapter(5500, "End Credits")], length, MediaKind.Movie));
    }

    [Fact]
    public void TheLastChapter_NeedsTheLengthToEnd() =>
        Assert.Empty(MediaSegments.FromChapters([Chapter(0, "Part A"), Chapter(1300, "Ending")], null, MediaKind.Episode));

    [Fact]
    public void TwoHalvesOfOneKind_AreOne_AndAMarkASecondLongIsNone()
    {
        Assert.Equal([Segment(SegmentKind.Credits, 1300, 1420)], MediaSegments.Tidy(
        [
            Segment(SegmentKind.Credits, 1360, 1420), Segment(SegmentKind.Credits, 1300, 1360),
            Segment(SegmentKind.Intro, 10, 11), Segment(SegmentKind.Intro, 50, 40),
        ]));
    }

    [Fact]
    public async Task TheServersMarks_AreRead_AndOneWithoutAKnownKindIsNot()
    {
        var item = Guid.NewGuid();
        var library = MetadataTests.Server(_ => $$"""
            { "Items": [
              { "Id": "{{Guid.NewGuid()}}", "ItemId": "{{item}}", "Type": "Outro", "StartTicks": 13000000000, "EndTicks": 13900000000 },
              { "Id": "{{Guid.NewGuid()}}", "ItemId": "{{item}}", "Type": "Intro", "StartTicks": 1000000000, "EndTicks": 1900000000 },
              { "Id": "{{Guid.NewGuid()}}", "ItemId": "{{item}}", "Type": "Unknown", "StartTicks": 0, "EndTicks": 900000000 }
            ], "TotalRecordCount": 3, "StartIndex": 0 }
            """, out var asked);

        var segments = await library.GetSegmentsAsync(item.ToString("N"));

        Assert.True(segments.Ok);
        Assert.Equal([Segment(SegmentKind.Intro, 100, 190), Segment(SegmentKind.Credits, 1300, 1390)], segments.Value);
        Assert.Contains("/MediaSegments/", Assert.Single(asked));
    }

    [Fact]
    public void ADownloadKeepsTheServersMarks_AndOneMadeBeforeThemHasNone()
    {
        var item = new DownloadedItem { Id = "e1", Name = "One" };
        item.Segments.Add(new DownloadedSegment { Kind = SegmentKind.Credits, StartTicks = 1, EndTicks = 2 });
        string json = JsonSerializer.Serialize(item);
        Assert.Contains("\"Credits\"", json);
        Assert.Equal(SegmentKind.Credits, Assert.Single(JsonSerializer.Deserialize<DownloadedItem>(json)!.Segments).Kind);
        Assert.Empty(JsonSerializer.Deserialize<DownloadedItem>("""{ "Id": "e1", "Name": "One" }""")!.Segments);
    }
}
