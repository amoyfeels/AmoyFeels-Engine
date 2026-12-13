using System.Text;

namespace AmoyFeels;

/// <summary>One glyph's draw quad (device-agnostic: feed it to the sprite batcher).
/// <see cref="Page"/> selects the atlas page; <see cref="Emoji"/> marks a premultiplied
/// color bitmap (emoji) that must draw with the premultiplied-alpha material.</summary>
public struct GlyphQuad
{
    /// <summary>Top-left corner of the glyph image, in layout space.</summary>
    public float2 Position;
    public float2 Size;
    public float2 UvMin;
    public float2 UvMax;
    public float4 Color;
    public int Page;
    public bool Emoji;
}

/// <summary>The result of laying out a string: draw quads plus the block's measured size.</summary>
public readonly struct TextLayoutResult
{
    public GlyphQuad[] Quads { get; }
    public float2 Size { get; }

    public TextLayoutResult(GlyphQuad[] quads, float2 size)
    {
        Quads = quads;
        Size = size;
    }
}

/// <summary>
/// Turns strings into <see cref="GlyphQuad"/>s against an <see cref="SdfAtlas"/>.
///
/// Coordinate convention: <c>origin</c> is the TOP-LEFT of the text block and the layout
/// grows +X right and +Y DOWN (screen convention) — flip to a y-up world at draw time.
/// Word wrapping breaks at spaces when the line would exceed <c>maxWidth</c>; words
/// longer than the line hard-break per glyph; '\n' starts a new line and '\t' advances
/// four spaces. Kerning is not applied (a later refinement); advances come from the
/// hinted glyph metrics.
///
/// The string is decoded per RUNE (not per char): emoji beyond the BMP arrive as
/// surrogate pairs and would split into two unknown glyphs otherwise.
/// </summary>
public static class TextLayout
{
    /// <summary>
    /// Lays out <paramref name="text"/> starting at <paramref name="origin"/>. Pass
    /// <c>maxWidth &lt;= 0</c> to disable wrapping (only '\n' breaks lines).
    /// </summary>
    public static TextLayoutResult Layout(SdfAtlas atlas, string text, float2 origin, float maxWidth, float4 color)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        text ??= string.Empty;

        // decode UTF-16 -> runes (surrogate pairs become single codepoints)
        var runes = new Rune[text.Length];
        var runeCount = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var hi = text[i];
            if (char.IsHighSurrogate(hi) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])
                && Rune.TryCreate(hi, text[i + 1], out var pair))
            {
                runes[runeCount++] = pair;
                i++;
            }
            else if (!char.IsSurrogate(hi) && Rune.TryCreate(hi, out var single))
            {
                runes[runeCount++] = single;
            }
            else
            {
                runes[runeCount++] = new Rune(0xFFFD); // replacement character
            }
        }

        var quads = new List<GlyphQuad>(runeCount);
        var ascent = atlas.Ascent;
        var lineHeight = atlas.LineHeight;

        var penX = origin.X;
        var penY = origin.Y; // top of the current line
        var maxLineWidth = 0f;
        var lineEndX = origin.X;
        var lines = 1;

        void NewLine()
        {
            maxLineWidth = Math.Max(maxLineWidth, lineEndX - origin.X);
            penX = origin.X;
            lineEndX = origin.X;
            penY += lineHeight;
            lines++;
        }

        float AdvanceOf(int index)
        {
            if (runes[index].Value == '\t')
                return SpaceAdvance() * 4;
            atlas.TryGetGlyph((uint)runes[index].Value, out var g);
            return g.Advance;
        }

        float SpaceAdvance()
        {
            atlas.TryGetGlyph(' ', out var space);
            return space.Advance;
        }

        float WidthOf(int start, int end)
        {
            var w = 0f;
            for (var i = start; i < end; i++)
                w += AdvanceOf(i);
            return w;
        }

        void EmitGlyph(int index)
        {
            var value = runes[index].Value;
            if (value == '\t')
            {
                penX += AdvanceOf(index);
                lineEndX = penX;
                return;
            }

            atlas.TryGetGlyph((uint)value, out var g);
            if (g.HasImage)
            {
                quads.Add(new GlyphQuad
                {
                    Position = new float2(penX + g.BitmapLeft, penY + ascent - g.BitmapTop),
                    Size = new float2(g.Width, g.Height),
                    UvMin = new float2(g.U0, g.V0),
                    UvMax = new float2(g.U1, g.V1),
                    Color = color,
                    Page = g.Page,
                    Emoji = g.Emoji,
                });
            }

            penX += g.Advance;
            lineEndX = penX;
        }

        // Greedy wrap: words are kept whole when they fit, hard-broken when they don't.
        // Spaces are deferred until the next word is emitted, so a trailing space never
        // inflates the measured line width past maxWidth.
        var right = origin.X + maxWidth;
        var wrap = maxWidth > 0;
        var pendingSpaces = 0;
        var i0 = 0;
        while (i0 <= runeCount)
        {
            var i1 = i0;
            while (i1 < runeCount && runes[i1].Value != '\n' && runes[i1].Value != ' ')
                i1++;

            if (i1 > i0) // a word
            {
                if (pendingSpaces > 0 && penX > origin.X)
                    penX += SpaceAdvance() * pendingSpaces;
                pendingSpaces = 0;

                var wordWidth = WidthOf(i0, i1);
                if (wrap && penX > origin.X && penX + wordWidth > right)
                    NewLine();

                for (var i = i0; i < i1; i++)
                {
                    if (wrap && penX > origin.X && penX + AdvanceOf(i) > right)
                        NewLine();
                    EmitGlyph(i);
                }
            }

            if (i1 >= runeCount)
                break;

            if (runes[i1].Value == '\n')
            {
                pendingSpaces = 0;
                NewLine();
                i0 = i1 + 1;
                continue;
            }

            pendingSpaces++; // consumed by the next word, or dropped at a line end
            i0 = i1 + 1;
        }

        maxLineWidth = Math.Max(maxLineWidth, lineEndX - origin.X);
        return new TextLayoutResult(quads.ToArray(), new float2(maxLineWidth, lines * lineHeight));
    }
}
