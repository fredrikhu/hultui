using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

/// <summary>
/// The ring of dots a <see cref="SpinnerElement"/> draws, and the busy mark a
/// <see cref="ComboBoxElement"/> draws in its drop button while a completion is pending.
///
/// <para>Shared rather than copied so the two read as the same "working on it" at a glance: a ring
/// drawn two ways in two files drifts apart the first time one of them is touched.</para>
/// </summary>
internal static class SpinnerRingPainter
{
    /// <summary>Draws the ring centred on (<paramref name="cx"/>, <paramref name="cy"/>), with the
    /// dot that <paramref name="phase"/> (0 to 1, clockwise) puts in the lead fully opaque and the
    /// tail fading behind it to <paramref name="tailAlpha"/>; or, <paramref name="pulsing"/>, with every
    /// dot as strong as the others (<see cref="BusyPulse"/>).</summary>
    internal static void Draw(IRenderContext ctx, float cx, float cy, float size, Color color, int dotCount, float phase, float tailAlpha, bool pulsing)
    {
        int n = Math.Max(3, dotCount);
        // Dot diameter and ring radius from the size: dots touch neither each other nor
        // the edge, at any count that still looks like a ring.
        float dot = size * 0.22f;
        float radius = (size - dot) / 2;
        // Which dot leads: the phase turns clockwise, and the tail fades behind it in
        // equal steps down to tailAlpha.
        float lead = phase * n;
        for (int i = 0; i < n; i++)
        {
            float behind = ((lead - i) % n + n) % n;      // 0 = leading, n-1 = furthest back
            float alpha = 1f - (1f - tailAlpha) * (behind / (n - 1));
            var colour = pulsing ? BusyPulse.At(phase, color) : new Color(color.R, color.G, color.B, (byte)Math.Round(color.A * alpha));
            double angle = -Math.PI / 2 + i * (2 * Math.PI / n);
            float x = cx + radius * (float)Math.Cos(angle);
            float y = cy + radius * (float)Math.Sin(angle);
            ctx.DrawRoundedRect(new Rect(x - dot / 2, y - dot / 2, dot, dot), new CornerRadius(dot / 2), colour, Color.Transparent, default);
        }
    }
}
