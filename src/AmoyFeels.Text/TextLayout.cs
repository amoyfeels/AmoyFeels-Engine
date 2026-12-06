using AmoyFeels.Numerics;

namespace AmoyFeels.Text;

/// <summary>One glyph's draw quad (device-agnostic: feed it to the sprite batcher).</summary>
public struct GlyphQuad
{
    /// <summary>Top-left corner of the glyph image, in layout space.</summary>
    public float2 Position;
    public float2 Size;
    public float2 UvMin;
    public float2 UvMax;
    public float4 Color;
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
/// Turns strings into <see cref="GlyphQuad"/>s against a <see cref="FontAtlas"/>.
///
/// Coordinate convention: <c>origin</c> is the TOP-LEFT of the text block and the layout
/// grows +X right and +Y DOWN (screen convention) — flip to a y-up world at draw time.
/// Word wrapping breaks at spaces when the line would exceed <c>maxWidth</c>; words
/// longer than the line hard-break per glyph; '\n' starts a new line and '\t' advances
/// four spaces. Kerning is not applied in v1 (FreeType kerning tables are a later
/// refinement); advances come from the hinted glyph metrics.
/// </summary>
public static class TextLayout
{
    /// <summary>
    /// Lays out <paramref name="text"/> starting at <paramref name="origin"/>. Pass
    /// <c>maxWidth &lt;= 0</c> to disable wrapping (only '\n' breaks lines).
    /// </summary>
    public static TextLayoutResult Layout(FontAtlas atlas, string text, float2 origin, float maxWidth, float4 color)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        text ??= string.Empty;

        var quads = new List<GlyphQuad>(text.Length);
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

        float WidthOf(string s, int start, int end)
        {
            var w = 0f;
            for (var i = start; i < end; i++)
                w += AdvanceOf(s[i]);
            return w;
        }

        float AdvanceOf(char c) => c switch
        {
            '\t' => atlas.Glyphs[' ' - FontAtlas.FirstChar].Advance * 4,
            _ when c >= FontAtlas.FirstChar && c <= FontAtlas.LastChar => atlas.Glyphs[c - FontAtlas.FirstChar].Advance,
            _ => atlas.Glyphs[' ' - FontAtlas.FirstChar].Advance, // unknown glyph: space advance
        };

        void EmitGlyph(char c)
        {
            if (c == '\t')
            {
                penX += AdvanceOf('\t');
                lineEndX = penX;
                return;
            }

            if (c < FontAtlas.FirstChar || c > FontAtlas.LastChar)
            {
                penX += AdvanceOf(c);
                lineEndX = penX;
                return;
            }

            ref var g = ref atlas.Glyphs[c - FontAtlas.FirstChar];
            if (g.HasImage)
            {
                quads.Add(new GlyphQuad
                {
                    Position = new float2(penX + g.BitmapLeft, penY + ascent - g.BitmapTop),
                    Size = new float2(g.Width, g.Height),
                    UvMin = new float2(g.U0, g.V0),
                    UvMax = new float2(g.U1, g.V1),
                    Color = color,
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
        while (i0 <= text.Length)
        {
            var i1 = i0;
            while (i1 < text.Length && text[i1] != '\n' && text[i1] != ' ')
                i1++;

            if (i1 > i0) // a word
            {
                if (pendingSpaces > 0 && penX > origin.X)
                    penX += AdvanceOf(' ') * pendingSpaces;
                pendingSpaces = 0;

                var wordWidth = WidthOf(text, i0, i1);
                if (wrap && penX > origin.X && penX + wordWidth > right)
                    NewLine();

                for (var i = i0; i < i1; i++)
                {
                    if (wrap && penX > origin.X && penX + AdvanceOf(text[i]) > right)
                        NewLine();
                    EmitGlyph(text[i]);
                }
            }

            if (i1 >= text.Length)
                break;

            if (text[i1] == '\n')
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
