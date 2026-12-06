/*
 * TextStorySmoke
 *
 * Headless smoke test for AmoyFeels.Text + AmoyFeels.Story: rasterises a system font into a
 * FreeType atlas, lays out wrapped text into glyph quads, then runs a 3-node visual
 * novel dialogue (intro -> choice of 2 -> two endings) through the typewriter runner.
 * Prints "TextStorySmoke OK" and exits 0.
 * Revision 2: wrap-width verification (runfile cache-bust).
 */
#:project ../src/AmoyFeels.Text/AmoyFeels.Text.csproj
#:project ../src/AmoyFeels.Story/AmoyFeels.Story.csproj

using AmoyFeels.Story;
using AmoyFeels.Text;
using AmoyFeels.Numerics;

static void Require(bool condition, string what)
{
    if (!condition)
        throw new Exception($"REQUIREMENT FAILED: {what}");
}

// ---- Part 1: FreeType atlas + layout -------------------------------------

var fontPath = SystemFont.FindSystemFont();
if (fontPath is null)
{
    Console.WriteLine("text part SKIPPED (no system font)");
}
else
{
    Console.WriteLine($"system font: {fontPath}");
    using var atlas = new FontAtlas(fontPath, 24);
    Console.WriteLine($"atlas: {atlas.Width}x{atlas.Height}, lineHeight {atlas.LineHeight:F2}px");

    Require(atlas.Rgba.Length == atlas.Width * atlas.Height * 4, "atlas byte length");
    var alphaPixels = 0;
    for (var i = 3; i < atlas.Rgba.Length; i += 4)
    {
        if (atlas.Rgba[i] != 0)
            alphaPixels++;
    }

    Require(alphaPixels > 100, $"atlas has real glyphs (non-zero alpha pixels: {alphaPixels})");
    Console.WriteLine($"atlas glyph coverage pixels: {alphaPixels}");

    var white = new float4(1, 1, 1, 1);
    var wrapped = TextLayout.Layout(atlas,
        "The quick brown fox jumps over the lazy dog. Pack my box with five dozen liquor jugs.",
        new float2(0, 0), 200f, white);
    Console.WriteLine($"wrapped layout: {wrapped.Quads.Length} quads, size {wrapped.Size.X:F1}x{wrapped.Size.Y:F1}");
    Require(wrapped.Quads.Length > 30, "wrapped layout produced glyph quads");
    Require(wrapped.Size.X <= 200.5f, $"wrapped lines respect maxWidth (widest {wrapped.Size.X:F1})");
    Require(wrapped.Size.Y > atlas.LineHeight, "wrapped text spans multiple lines");

    var twoLines = TextLayout.Layout(atlas, "line one\nline two", new float2(10, 20), 0f, white);
    Console.WriteLine($"explicit-lines layout: {twoLines.Quads.Length} quads, size {twoLines.Size.X:F1}x{twoLines.Size.Y:F1}");
    Require(Math.Abs(twoLines.Size.Y - atlas.LineHeight * 2) < 0.01f, "\\n produces exactly two lines");
    // Quads are glyph IMAGES (pen origin + left side bearing), so the first quad's X
    // sits a couple of pixels right of the pen origin for a letter like 'l'.
    Require(twoLines.Quads[0].Position.X >= 10f && twoLines.Quads[0].Position.X <= 13f,
        $"first quad sits at origin X plus side bearing (got {twoLines.Quads[0].Position.X:F1})");

    Console.WriteLine("text part OK");
}

// ---- Part 2: dialogue graph + typewriter runner ---------------------------

var graph = new DialogueGraph
{
    StartNodeId = "intro",
};
graph.Add(new DialogueNode("intro", "Welcome, traveller. Will you stay a while?", "Guide",
    choices:
    [
        new Choice("Stay a while", "stayed"),
        new Choice("Leave", "left"),
    ]));
graph.Add(new DialogueNode("stayed", "Then let us rest by the fire.", "Guide"));
graph.Add(new DialogueNode("left", "Farewell, then.", "Guide"));

var runner = new DialogueRunner(graph);
runner.Start();

runner.Update(0.25f); // 40 chars/s -> 10 characters revealed
Console.WriteLine($"partial reveal: \"{runner.VisibleText}\" progress {runner.RevealProgress01:F2}");
Require(runner.VisibleText.Length == 10, $"typewriter reveals 10 chars in 0.25s (got {runner.VisibleText.Length})");
Require(!runner.IsFullyRevealed, "not fully revealed yet");
Require(runner.CurrentChoices.Length == 0, "choices stay hidden until fully revealed");

runner.CompleteReveal();
Console.WriteLine($"full reveal: \"{runner.VisibleText}\"");
Require(runner.IsFullyRevealed, "CompleteReveal reveals everything");
Require(runner.CurrentChoices.Length == 2, "two choices appear after the reveal");

Require(!runner.Advance(), "Advance on a choice node waits for Select");
Require(!runner.Select(2), "out-of-range choice is rejected");
Require(!runner.Select(-1), "negative choice is rejected");

Require(runner.Select(1), "Select(1) jumps to the 'left' ending");
Console.WriteLine($"after Select(1): node text \"{runner.VisibleText}\"");

runner.Update(1.0f); // reveal the ending line
Require(runner.IsFullyRevealed, "ending line fully revealed");
Require(runner.CurrentChoices.Length == 0, "ending node has no choices");
Require(runner.Advance(), "Advance past the final node");
Require(runner.IsFinished, "dialogue finished");
Require(!runner.Advance(), "Advance on a finished dialogue does nothing");
Console.WriteLine("story part OK");

Console.WriteLine("TextStorySmoke OK");
