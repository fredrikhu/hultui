using System.Globalization;

namespace HultUI.Core.Printing;

/// <summary>A sheet of paper, upright, in layout units: 96 to the inch.</summary>
public readonly record struct PaperSize(float Width, float Height)
{
    /// <summary>A millimetre, in layout units.</summary>
    public const float UnitsPerMillimeter = 96f / 25.4f;

    public static PaperSize A3 { get; } = FromMillimeters(297, 420);
    public static PaperSize A4 { get; } = FromMillimeters(210, 297);
    public static PaperSize A5 { get; } = FromMillimeters(148, 210);
    /// <summary>8½ × 11 inches.</summary>
    public static PaperSize Letter { get; } = new(816, 1056);
    /// <summary>8½ × 14 inches.</summary>
    public static PaperSize Legal { get; } = new(816, 1344);
    /// <summary>11 × 17 inches.</summary>
    public static PaperSize Tabloid { get; } = new(1056, 1632);

    public static PaperSize FromMillimeters(float width, float height) => new(width * UnitsPerMillimeter, height * UnitsPerMillimeter);

    /// <summary>The paper of the user's region (<see cref="RegionInfo.CurrentRegion"/>): <see cref="Letter"/> in North
    /// America and the countries that use its sizes, <see cref="A4"/> everywhere else.</summary>
    public static PaperSize Local
    {
        get
        {
            try { return Of(RegionInfo.CurrentRegion); }
            catch (ArgumentException) { return A4; }   // the invariant culture is in no region
        }
    }

    // CLDR's territories whose paper size is US Letter.
    internal static PaperSize Of(RegionInfo region) => region.TwoLetterISORegionName is
        "US" or "CA" or "MX" or "PR" or "PH" or "CL" or "CO" or "VE" or "CR" or "GT" or "NI" or "PA" or "SV" or "BZ"
        ? Letter : A4;
}
