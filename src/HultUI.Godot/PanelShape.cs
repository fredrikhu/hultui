using G = global::Godot;

namespace HultUI.Godot;

/// <summary>The surface a panel is on, as its mesh has it: triangles, and where on the picture each of their corners is.
/// Finds the point of the picture a ray meets, and the point in space of one of the picture's.</summary>
/// <remarks>From the picture's coordinates and not the mesh's size, so a curved screen is no other case than a flat
/// one.</remarks>
internal sealed class PanelShape
{
    // Without it a ray along the edge two triangles share can miss both.
    private const float Edge = 0.0001f;

    private readonly G.Vector3[] _corners;
    private readonly G.Vector2[] _on;

    /// <param name="corners">Three for each triangle, clockwise seen from its front, as Godot has them.</param>
    /// <param name="on">Where on the picture each of them is, from 0,0 at the top left to 1,1.</param>
    public PanelShape(G.Vector3[] corners, G.Vector2[] on)
    {
        if (corners.Length != on.Length || corners.Length % 3 != 0) throw new ArgumentException("three corners for each triangle", nameof(on));
        _corners = corners;
        _on = on;
    }

    /// <summary>What a mesh is made of. One without texture coordinates has no place for a picture, and no triangle here.</summary>
    public static PanelShape Of(G.Mesh mesh)
    {
        List<G.Vector3> corners = [];
        List<G.Vector2> on = [];
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            if (mesh is G.ArrayMesh made && made.SurfaceGetPrimitiveType(surface) != G.Mesh.PrimitiveType.Triangles) continue;
            var arrays = mesh.SurfaceGetArrays(surface);
            var at = arrays[(int)G.Mesh.ArrayType.Vertex].AsVector3Array();
            var uv = arrays[(int)G.Mesh.ArrayType.TexUV].AsVector2Array();
            int[] order = arrays[(int)G.Mesh.ArrayType.Index].AsInt32Array();
            arrays.Dispose();
            if (uv.Length != at.Length) continue;
            int count = order.Length > 0 ? order.Length : at.Length;
            for (int i = 0; i < count - count % 3; i++)
            {
                int corner = order.Length > 0 ? order[i] : i;
                corners.Add(at[corner]);
                on.Add(uv[corner]);
            }
        }
        return new PanelShape([.. corners], [.. on]);
    }

    /// <summary><paramref name="Far"/> is how far along the ray, in lengths of its direction, and <paramref name="On"/> where
    /// on the picture.</summary>
    public readonly record struct Meeting(float Far, G.Vector2 On, int Triangle);

    /// <summary>The nearest point where the ray comes upon the front of the surface.</summary>
    public Meeting? Meet(G.Vector3 from, G.Vector3 along)
    {
        Meeting? nearest = null;
        for (int triangle = 0; triangle < _corners.Length / 3; triangle++)
            if (Meet(triangle, from, along, beyond: false) is { } here && !(nearest?.Far <= here.Far)) nearest = here;
        return nearest;
    }

    /// <summary>Where the ray would meet a triangle that went on for ever: what is dragged goes on past the edge.</summary>
    public Meeting? MeetBeyond(int triangle, G.Vector3 from, G.Vector3 along) =>
        (uint)triangle < _corners.Length / 3 ? Meet(triangle, from, along, beyond: true) : null;

    // Möller and Trumbore's: solves from + far * along = a + u * (b - a) + v * (c - a).
    private Meeting? Meet(int triangle, G.Vector3 from, G.Vector3 along, bool beyond)
    {
        int i = triangle * 3;
        var a = _corners[i];
        G.Vector3 ab = _corners[i + 1] - a, ac = _corners[i + 2] - a;
        var p = along.Cross(ac);
        float turn = ab.Dot(p);
        // Negative from the front, 0 along the surface.
        if (!(turn < 0)) return null;
        var t = from - a;
        float u = t.Dot(p) / turn;
        var q = t.Cross(ab);
        float v = along.Dot(q) / turn;
        float far = ac.Dot(q) / turn;
        if (!(far > 0) || (!beyond && (u < -Edge || v < -Edge || u + v > 1 + Edge))) return null;
        return new Meeting(far, _on[i] + u * (_on[i + 1] - _on[i]) + v * (_on[i + 2] - _on[i]), triangle);
    }

    /// <summary>Where in space a point of the picture is; null where the mesh shows no part of it.</summary>
    public G.Vector3? At(G.Vector2 on)
    {
        for (int i = 0; i < _corners.Length; i += 3)
        {
            var a = _on[i];
            G.Vector2 ab = _on[i + 1] - a, ac = _on[i + 2] - a, t = on - a;
            float all = ab.Cross(ac);
            if (all == 0) continue;
            float u = t.Cross(ac) / all, v = ab.Cross(t) / all;
            if (u < -Edge || v < -Edge || u + v > 1 + Edge) continue;
            return _corners[i] + u * (_corners[i + 1] - _corners[i]) + v * (_corners[i + 2] - _corners[i]);
        }
        return null;
    }
}
