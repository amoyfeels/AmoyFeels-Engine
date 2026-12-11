
using AmoyFeels;
namespace AmoyFeels;

/// <summary>
/// Free-form 2D shapes (lines, rects, circles, polygons) drawn through the sprite batch:
/// every shape is tessellated into <see cref="Quad2D"/>s over a 1×1 white texture tinted per
/// shape, so shapes layer, sort and batch exactly like sprites.
///
/// Construct one per <see cref="Renderer"/> OUTSIDE an open frame (it creates its white
/// texture through <see cref="Renderer.CreateTexture2D"/>); the texture is owned by the
/// renderer and dies with it, so there is nothing to dispose.
///
/// Geometry is world units (Y-up), thickness is world units. Fills never overlap themselves
/// (circle/polygon fills are edge-sharing fans), so translucent colours blend exactly once.
/// Outline joints are butt-capped: consecutive chords meet without overlap and leave a small
/// notch on the outside of sharp corners.
/// </summary>
public sealed class ShapeBatch
{
    private readonly Renderer _renderer;
    private readonly Texture2D _white;

    /// <summary>Creates the batch (and its white texture) on <paramref name="renderer"/>. Call outside BeginFrame/EndFrame.</summary>
    public ShapeBatch(Renderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        _renderer = renderer;
        _white = renderer.CreateTexture2D(1, 1, [255, 255, 255, 255]);
    }

    /// <summary>
    /// A line segment from <paramref name="a"/> to <paramref name="b"/>, <paramref name="thickness"/>
    /// world units wide. A zero-length segment draws nothing.
    /// </summary>
    public void Line(float2 a, float2 b, float thickness, float4 color, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        if (thickness <= 0)
            throw new ArgumentOutOfRangeException(nameof(thickness), "Line thickness must be positive.");

        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length <= 0)
            return;

        var nx = -dy / length * (thickness * 0.5f);
        var ny = dx / length * (thickness * 0.5f);
        Draw(new Quad2D
        {
            TopLeft = new float2(a.X + nx, a.Y + ny),
            TopRight = new float2(b.X + nx, b.Y + ny),
            BottomRight = new float2(b.X - nx, b.Y - ny),
            BottomLeft = new float2(a.X - nx, a.Y - ny),
            Color = color,
            Layer = layer,
            Blend = blend,
        });
    }

    /// <summary>A filled axis-aligned rectangle. Corner order of the arguments does not matter.</summary>
    public void Rect(float2 min, float2 max, float4 color, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        var x0 = MathF.Min(min.X, max.X);
        var x1 = MathF.Max(min.X, max.X);
        var y0 = MathF.Min(min.Y, max.Y);
        var y1 = MathF.Max(min.Y, max.Y);
        Draw(new Quad2D
        {
            TopLeft = new float2(x0, y1),
            TopRight = new float2(x1, y1),
            BottomRight = new float2(x1, y0),
            BottomLeft = new float2(x0, y0),
            Color = color,
            Layer = layer,
            Blend = blend,
        });
    }

    /// <summary>
    /// A rectangle outline centred on the rectangle's edge, <paramref name="thickness"/> world
    /// units wide (so it straddles the edge by half inside, half outside). Built from four
    /// non-overlapping bars, so translucent corners blend once.
    /// </summary>
    public void RectOutline(float2 min, float2 max, float thickness, float4 color, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        if (thickness <= 0)
            throw new ArgumentOutOfRangeException(nameof(thickness), "Outline thickness must be positive.");

        var x0 = MathF.Min(min.X, max.X);
        var x1 = MathF.Max(min.X, max.X);
        var y0 = MathF.Min(min.Y, max.Y);
        var y1 = MathF.Max(min.Y, max.Y);
        var h = thickness * 0.5f;

        Rect(new float2(x0 - h, y1 - h), new float2(x1 + h, y1 + h), color, layer, blend);
        Rect(new float2(x0 - h, y0 - h), new float2(x1 + h, y0 + h), color, layer, blend);
        Rect(new float2(x0 - h, y0 + h), new float2(x0 + h, y1 - h), color, layer, blend);
        Rect(new float2(x1 - h, y0 + h), new float2(x1 + h, y1 - h), color, layer, blend);
    }

    /// <summary>
    /// A filled circle as a <paramref name="segments"/>-gon fan (3 or more). The polygon is
    /// inscribed, so the fill stops just short of the true circle between vertices. Any
    /// positive radius renders a scaled disc (below ~0.5 world units it reads as a dot);
    /// non-finite center/radius is rejected — NaN corners would rasterize as garbage.
    /// POSITIONAL-ARG WARNING: the parameter order is (center, radius, color, segments,
    /// layer, …) — a layer passed in 4th place becomes the SEGMENT count.
    /// </summary>
    public void Circle(float2 center, float radius, float4 color, int segments = 32, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        ValidateCircle(center, radius, segments);
        for (var i = 0; i < segments; i++)
        {
            Triangle(
                center,
                RimPoint(center, radius, i, segments),
                RimPoint(center, radius, i + 1, segments),
                color, layer, blend);
        }
    }

    /// <summary>
    /// A circle outline centred on the radius, <paramref name="thickness"/> world units wide.
    /// A ring of non-overlapping trapezoids (not chord segments), so it has no joint gaps;
    /// <paramref name="thickness"/> larger than the diameter clamps the inner radius to 0.
    /// </summary>
    public void CircleOutline(float2 center, float radius, float thickness, float4 color, int segments = 32, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        ValidateCircle(center, radius, segments);
        if (thickness <= 0)
            throw new ArgumentOutOfRangeException(nameof(thickness), "Outline thickness must be positive.");

        var inner = MathF.Max(0, radius - thickness * 0.5f);
        var outer = radius + thickness * 0.5f;
        for (var i = 0; i < segments; i++)
        {
            Draw(new Quad2D
            {
                TopLeft = RimPoint(center, outer, i, segments),
                TopRight = RimPoint(center, outer, i + 1, segments),
                BottomRight = RimPoint(center, inner, i + 1, segments),
                BottomLeft = RimPoint(center, inner, i, segments),
                Color = color,
                Layer = layer,
                Blend = blend,
            });
        }
    }

    /// <summary>
    /// A filled polygon, triangulated as a fan from <paramref name="points"/>[0]. Exactly
    /// correct for convex polygons; a concave polygon can over-blend where the fan overlaps
    /// itself. Needs 3 or more points.
    /// </summary>
    public void Polygon(ReadOnlySpan<float2> points, float4 color, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        if (points.Length < 3)
            throw new ArgumentException("A polygon needs at least 3 points.", nameof(points));

        for (var i = 1; i < points.Length - 1; i++)
            Triangle(points[0], points[i], points[i + 1], color, layer, blend);
    }

    /// <summary>
    /// A polygon outline of butt-capped chords between consecutive points
    /// (<paramref name="closed"/> adds the closing edge). Needs 2 or more points.
    /// </summary>
    public void PolygonOutline(ReadOnlySpan<float2> points, float thickness, float4 color, bool closed = true, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        if (points.Length < 2)
            throw new ArgumentException("A polygon outline needs at least 2 points.", nameof(points));

        for (var i = 0; i < points.Length - 1; i++)
            Line(points[i], points[i + 1], thickness, color, layer, blend);
        if (closed)
            Line(points[^1], points[0], thickness, color, layer, blend);
    }

    /// <summary>A filled rectangle centred at <paramref name="center"/>, rotated by <paramref name="rotationRadians"/> (counter-clockwise in Y-up world space).</summary>
    public void RotatedRect(float2 center, float2 size, float rotationRadians, float4 color, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        var hw = size.X * 0.5f;
        var hh = size.Y * 0.5f;
        var cos = MathF.Cos(rotationRadians);
        var sin = MathF.Sin(rotationRadians);
        float2 Rot(float x, float y) => new(center.X + x * cos - y * sin, center.Y + x * sin + y * cos);
        Draw(new Quad2D
        {
            TopLeft = Rot(-hw, hh),
            TopRight = Rot(hw, hh),
            BottomRight = Rot(hw, -hh),
            BottomLeft = Rot(-hw, -hh),
            Color = color,
            Layer = layer,
            Blend = blend,
        });
    }

    /// <summary>A filled ellipse centred at <paramref name="center"/> with semi-axes <paramref name="radiusX"/> and <paramref name="radiusY"/>.</summary>
    public void Ellipse(float2 center, float radiusX, float radiusY, float4 color, int segments = 32, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        if (!float.IsFinite(radiusX) || radiusX <= 0)
            throw new ArgumentOutOfRangeException(nameof(radiusX), "Ellipse radiusX must be finite and positive.");
        if (!float.IsFinite(radiusY) || radiusY <= 0)
            throw new ArgumentOutOfRangeException(nameof(radiusY), "Ellipse radiusY must be finite and positive.");
        if (!float.IsFinite(center.X) || !float.IsFinite(center.Y))
            throw new ArgumentOutOfRangeException(nameof(center), "Ellipse center must be finite.");
        if (segments < 3)
            throw new ArgumentOutOfRangeException(nameof(segments), "An ellipse needs at least 3 segments.");

        var step = MathF.Tau / segments;
        for (var i = 0; i < segments; i++)
        {
            var a0 = i * step;
            var a1 = (i + 1) * step;
            Triangle(
                center,
                new float2(center.X + MathF.Cos(a0) * radiusX, center.Y + MathF.Sin(a0) * radiusY),
                new float2(center.X + MathF.Cos(a1) * radiusX, center.Y + MathF.Sin(a1) * radiusY),
                color, layer, blend);
        }
    }

    /// <summary>One filled triangle (the fan primitive under Circle and Polygon).</summary>
    public void Triangle(float2 a, float2 b, float2 c, float4 color, int layer = 0, BlendMode blend = BlendMode.Alpha)
    {
        Draw(new Quad2D
        {
            TopLeft = a,
            TopRight = b,
            BottomRight = c,
            BottomLeft = c,
            Color = color,
            Layer = layer,
            Blend = blend,
        });
    }

    private void Draw(in Quad2D quad) => _renderer.DrawQuad(_white, in quad);

    private static float2 RimPoint(float2 center, float radius, int step, int segments)
    {
        var angle = step * (MathF.Tau / segments);
        return new float2(center.X + MathF.Cos(angle) * radius, center.Y + MathF.Sin(angle) * radius);
    }

    private static void ValidateCircle(float2 center, float radius, int segments)
    {
        if (!float.IsFinite(radius) || radius <= 0)
            throw new ArgumentOutOfRangeException(nameof(radius), "Circle radius must be finite and positive.");
        if (!float.IsFinite(center.X) || !float.IsFinite(center.Y))
            throw new ArgumentOutOfRangeException(nameof(center), "Circle center must be finite.");
        if (segments < 3)
            throw new ArgumentOutOfRangeException(nameof(segments), "A circle needs at least 3 segments.");
    }
}
