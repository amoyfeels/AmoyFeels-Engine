using AmoyFeels.Numerics;

namespace AmoyFeels.Render;

/// <summary>
/// World-space picking over <see cref="Sprite2D"/> rectangles: convert the cursor with
/// <see cref="OrthoCamera2D.ScreenToWorld"/>, then hit-test here. This is the seam the
/// Panel's game view will use for click-select (exposed over GameLink later).
///
/// Hit-testing is AABB: the sprite's unrotated rectangle in world space (the region its
/// <see cref="Sprite2D.Position"/>, <see cref="Sprite2D.Size"/> and
/// <see cref="Sprite2D.Origin"/> span). <see cref="Sprite2D.Rotation"/> is IGNORED — the
/// bounds cover the unrotated rect, so a rotated sprite picks wide of its pixels. Fine for
/// editor selection and click targets; a rotated-rect test can come later.
/// </summary>
public static class Pick2D
{
    /// <summary>
    /// True when <paramref name="worldPoint"/> lies inside the sprite's world rectangle.
    /// Equivalent to <see cref="Topmost"/> over a one-sprite list.
    /// </summary>
    public static bool Hit(in Sprite2D sprite, float2 worldPoint)
    {
        var ox = sprite.Origin.X * sprite.Size.X;
        var oy = sprite.Origin.Y * sprite.Size.Y;
        return worldPoint.X >= sprite.Position.X - ox
            && worldPoint.X <= sprite.Position.X + sprite.Size.X - ox
            && worldPoint.Y >= sprite.Position.Y - (sprite.Size.Y - oy)
            && worldPoint.Y <= sprite.Position.Y + oy;
    }

    /// <summary>
    /// Index of the topmost sprite under <paramref name="worldPoint"/>, or −1 when the point
    /// hits nothing. Topmost = drawn last: highest <see cref="Sprite2D.Layer"/>, then latest
    /// in the list (call order within a layer), matching the batch's draw order.
    /// </summary>
    public static int Topmost(ReadOnlySpan<Sprite2D> sprites, float2 worldPoint)
    {
        // Draw order is (Layer, index) with later on top: one forward scan keeps the last
        // hit at the highest layer seen so far, so the winner is the sprite drawn last.
        var winner = -1;
        for (var i = 0; i < sprites.Length; i++)
        {
            if (!Hit(in sprites[i], worldPoint))
                continue;
            if (winner < 0 || sprites[i].Layer >= sprites[winner].Layer)
                winner = i;
        }

        return winner;
    }

    /// <summary>Like <see cref="Topmost"/> but also returns the picked sprite. False when nothing is hit.</summary>
    public static bool TryPick(ReadOnlySpan<Sprite2D> sprites, float2 worldPoint, out int index, out Sprite2D sprite)
    {
        index = Topmost(sprites, worldPoint);
        if (index < 0)
        {
            sprite = default;
            return false;
        }

        sprite = sprites[index];
        return true;
    }
}
