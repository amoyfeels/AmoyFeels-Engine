/*
 * CultureSmoke
 *
 * Lesson #10 guard: the host locale must never leak into user/agent-visible strings. Under a
 * comma-decimal culture (de-DE) default string interpolation renders 0.5f as "0,5", which
 * breaks agent-parsed output (the reported "volume: sfx = 0,5" bug). This smoke forces de-DE
 * and proves (a) the leak is real via default interpolation, and (b) every invariant idiom the
 * engine and demo now use (string.Create(InvariantCulture, ...), ToString(fmt, InvariantCulture),
 * FieldText.Float) produces "0.5". Runs like the GameLink culture check.
 * Prints "CultureSmoke OK" and exits 0.
 * Revision 1 (runfile cache-bust).
 */
#:project ../src/AmoyFeels.GameLink/AmoyFeels.GameLink.csproj

using System.Globalization;
using AmoyFeels.GameLink;

static void Require(bool condition, string what)
{
    if (!condition)
        throw new Exception($"REQUIREMENT FAILED: {what}");
}

var de = CultureInfo.GetCultureInfo("de-DE");
CultureInfo.CurrentCulture = de;
CultureInfo.DefaultThreadCurrentCulture = de;

// (a) The leak is real: default interpolation formats with CurrentCulture (de-DE -> "0,5").
var leaked = $"{0.5f:F1}";
Require(leaked == "0,5", $"expected de-DE default interpolation of 0.5f:F1 to be '0,5', got '{leaked}'");
Console.WriteLine($"under de-DE, default '{{0.5f:F1}}' renders '{leaked}' — the leak is real");

// (b) The exact invariant idiom the fixed DemoGame strings use: string.Create(InvariantCulture, ...).
var volume = string.Create(CultureInfo.InvariantCulture, $"volume: sfx = {0.5f:F1}");
Require(volume == "volume: sfx = 0.5", $"expected 'volume: sfx = 0.5', got '{volume}'");
var frame = string.Create(CultureInfo.InvariantCulture, $"frame {8.4426f:F2} ms");
Require(frame == "frame 8.44 ms", $"expected 'frame 8.44 ms', got '{frame}'");

// (c) Inline-hole idiom: ToString(fmt, InvariantCulture).
Require(0.5f.ToString("F1", CultureInfo.InvariantCulture) == "0.5",
    "0.5f.ToString(F1, InvariantCulture) should be '0.5'");
Require(8.4426f.ToString("F2", CultureInfo.InvariantCulture) == "8.44",
    "8.4426f.ToString(F2, InvariantCulture) should be '8.44'");

// (d) The engine's agent-facing formatter (FieldText.Float) stays invariant.
Require(FieldText.Float(0.5f) == "0.5", $"FieldText.Float(0.5f) should be '0.5', got '{FieldText.Float(0.5f)}'");
Require(FieldText.Float(0.1f + 0.2f).Contains('.'), "FieldText.Float should use '.' as decimal separator");

Console.WriteLine($"FieldText.Float(0.5f) = '{FieldText.Float(0.5f)}' (invariant, agent-safe)");
Console.WriteLine("CultureSmoke OK");
