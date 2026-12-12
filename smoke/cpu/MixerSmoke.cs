/*
 * MixerSmoke
 *
 * The audio mixer's law: chain-product gains over the customer-defined bus tree,
 * mute/solo semantics, duck rules, the SoundLoad policy table, [mixer] settings
 * persistence, and — device permitting — THE LIVE-UPDATE ASSERT: a tree change
 * must reach playing voices (the backend gain, not just the cached number).
 *
 * Part 1 (pure, always runs): tree math + policy + persistence.
 * Part 2 (device): live voices + duck rules. SKIPPED cleanly without a device.
 * Prints "MixerSmoke OK (N checks)".
 */
#:project ../../src/AmoyFeels.Settings/AmoyFeels.Settings.csproj

using System.Globalization;
using AmoyFeels;

var checks = 0;
var failed = 0;

void Check(bool ok, string what)
{
    checks++;
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok) failed++;
}

static bool Near(float a, float b) => Math.Abs(a - b) < 1e-4f;

// ---- Part 1: tree math + policy + persistence (no device needed) ----

var mix = new Audio();
var a = mix.CreateBus("a");
var b = mix.CreateBus("b", a);
var c = mix.CreateBus("c", b);          // depth-3: master -> a -> b -> c

a.Gain = 0.5f;
b.Gain = 0.5f;
c.Gain = 0.25f;
Check(Near(c.EffectiveGain, 0.5f * 0.5f * 0.25f), "chain: depth-3 product 0.5×0.5×0.25 = 0.0625");
mix.Master.Gain = 0.5f;
Check(Near(c.EffectiveGain, 0.03125f), "chain: master 0.5 scales the whole chain");
Check(Near(a.EffectiveGain, 0.25f), "chain: a = own × master (0.5 × 0.5)");
mix.Master.Gain = 1f;

c.Gain = 2f;
Check(Near(c.Gain, 1f), "clamp: gain 2 stores 1");
c.Gain = -1f;
Check(Near(c.Gain, 0f), "clamp: gain -1 stores 0");
c.Gain = 0.25f;

// Mute: zeroes the subtree, ancestors untouched.
b.Mute = true;
Check(Near(c.EffectiveGain, 0f), "mute: muted bus's child goes silent");
Check(Near(b.EffectiveGain, 0f), "mute: the muted bus itself is silent");
Check(Near(a.EffectiveGain, 0.5f), "mute: ancestors unaffected");
b.Mute = false;

// Solo: only the solo'd chain sounds — ancestors' own plays are outside it.
c.Solo = true;
Check(Near(c.EffectiveGain, 0.0625f), "solo: the solo'd bus sounds");
Check(Near(a.EffectiveGain, 0f), "solo: everything outside the solo'd chain is silenced");
Check(Near(mix.Master.EffectiveGain, 0f), "solo: master's own plays silenced too (documented)");
c.Mute = true;
Check(Near(c.EffectiveGain, 0f), "solo: mute wins over solo");
c.Mute = false;
c.Solo = false;
Check(Near(c.EffectiveGain, 0.0625f), "solo: cleared — chain restored");

// Duck rules: while 'from' sounds, 'to' (its subtree) plays × factor.
var duckFrom = mix.CreateBus("duckFrom");
var duckTo = mix.CreateBus("duckTo");
var duckChild = mix.CreateBus("duckChild", duckTo);
mix.AddDuck(duckFrom, duckTo, 0.5f);
mix.Update(0.016f);   // nothing playing on duckFrom yet
Check(Near(duckChild.EffectiveGain, 1f), "duck: silent while the trigger bus is quiet");

// Policy table (the verdict's recommendation; explicit override always wins).
Check(SoundLoad.OnLoad == Sound.DefaultPolicyFor("coin.wav"), "policy: .wav -> on-load");
Check(SoundLoad.OnLoad == Sound.DefaultPolicyFor("steps.adpcm"), "policy: .adpcm -> on-load");
Check(SoundLoad.Stream == Sound.DefaultPolicyFor("theme.opus"), "policy: .opus -> stream");
Check(SoundLoad.Stream == Sound.DefaultPolicyFor("ambience.ogg"), "policy: .ogg -> stream");
Check(SoundLoad.Stream == Sound.DefaultPolicyFor("song.mp3"), "policy: .mp3 -> stream");
Check(SoundLoad.OnLoad == Sound.DefaultPolicyFor("mystery.xyz"), "policy: unknown ext -> on-load (honest default)");

// Explicit override beats the default.
var wavPath = Path.Combine(Path.GetTempPath(), $"amoyfeels-mixer-smoke-{Guid.NewGuid():N}.wav");
File.WriteAllBytes(wavPath, MakeWav(440f, 0.1f));
var overrideSound = Sound.Load(wavPath, SoundLoad.Stream);
Check(overrideSound.Policy == SoundLoad.Stream, "policy: explicit override wins over the .wav default");
var defaultSound = Sound.Load(wavPath);
Check(defaultSound.Policy == SoundLoad.OnLoad, "policy: same file without override keeps the default");

// Persistence round-trip ([mixer] keys via the settings conventions).
var storeDir = Path.Combine(Path.GetTempPath(), $"amoyfeels-mixer-settings-{Guid.NewGuid():N}");
Directory.CreateDirectory(storeDir);
var store = new SettingsStore("mixer-smoke", storeDir);
var junk = store.Load();
junk.SetExtra("game.difficulty", "hard");   // unknown keys must round-trip untouched
store.Save(junk);

SettingsAppliers.BindMixer(mix, store);
a.Gain = 0.42f;
mix.Master.Gain = 0.7f;
b.Mute = true;

var mix2 = new Audio();
var a2 = mix2.CreateBus("a");
var b2 = mix2.CreateBus("b", a2);
mix2.CreateBus("c", b2);
SettingsAppliers.BindMixer(mix2, store);
Check(Near(a2.Gain, 0.42f), "settings: gain restores across mixer instances");
Check(Near(mix2.Master.Gain, 0.7f), "settings: master gain restores");
Check(b2.Mute, "settings: mute restores");
var reloaded = store.Load();
Check(reloaded.Extra.Exists(kv => kv.Key == "game.difficulty" && kv.Value == "hard"),
    "settings: unknown keys round-trip untouched");
Check(reloaded.Extra.Exists(kv => kv.Key == "mixer.gain.a"), "settings: mixer keys land in the game's settings file");

// ---- Part 2: device round-trip (live voices + duck rules) ----

if (mix.Silent)
{
    Console.WriteLine("  (device part SKIPPED — no output device; tree law proven above)");
}
else
{
    // Reset the tree (the persistence section above deliberately changed it).
    mix.Master.Gain = 1f;
    b.Mute = false;
    a.Gain = 0.5f;
    b.Gain = 0.5f;
    c.Gain = 0.25f;

    var player = mix.Voices!;
    var handle = player.LoadTone(440, 1.0f);

    // THE LIVE-UPDATE ASSERT: play on c, then move an ancestor — the BACKEND
    // gain of the playing voice must follow (the tree reaches live voices).
    player.Play(handle, 1f, c);
    Check(Near(player.SourceGain(0), c.EffectiveGain), "live: voice starts at the chain's effective gain");
    a.Gain = 0.1f;
    Check(Near(player.SourceGain(0), 0.1f * 0.5f * 0.25f), "live: ancestor gain change REACHES the playing voice");
    c.Mute = true;
    Check(Near(player.SourceGain(0), 0f), "live: mute zeroes the playing voice");
    c.Mute = false;
    a.Gain = 0.5f;
    player.StopAll();

    // Duck: while duckFrom sounds, duckTo's subtree ducks by the factor.
    player.Play(handle, 1f, duckFrom);
    mix.Update(0.016f);
    Check(Near(duckTo.EffectiveGain, 0.5f), "duck: target bus ducked while the trigger plays");
    Check(Near(duckChild.EffectiveGain, 0.5f), "duck: the target's subtree ducks with it");
    Check(Near(duckFrom.EffectiveGain, 1f), "duck: the trigger bus itself is untouched");
    player.StopAll();
    mix.Update(0.016f);
    Check(Near(duckChild.EffectiveGain, 1f), "duck: released when playback stops");

    // The streaming channel follows the same tree (target bus chain).
    if (mix.Music is { } music)
    {
        music.Target = duckTo;
        Check(ReferenceEquals(music.Target, duckTo), "music: target bus reassigns live");
    }
}

File.Delete(wavPath);
Directory.Delete(storeDir, recursive: true);

if (failed > 0)
{
    Console.WriteLine($"MixerSmoke FAIL ({failed} of {checks} checks)");
    Environment.Exit(1);
}
Console.WriteLine($"MixerSmoke OK ({checks} checks)");

static byte[] MakeWav(float frequency, float seconds)
{
    // Minimal 16-bit mono PCM RIFF/WAVE, synthesised inline (no external file).
    const int sampleRate = 44100;
    var samples = (int)(sampleRate * seconds);
    var dataSize = samples * 2;
    var bytes = new byte[44 + dataSize];
    var s = bytes.AsSpan();
    "RIFF"u8.CopyTo(s);
    BitConverter.TryWriteBytes(s.Slice(4), 36 + dataSize);
    "WAVE"u8.CopyTo(s.Slice(8));
    "fmt "u8.CopyTo(s.Slice(12));
    BitConverter.TryWriteBytes(s.Slice(16), 16);
    BitConverter.TryWriteBytes(s.Slice(20), (short)1);
    BitConverter.TryWriteBytes(s.Slice(22), (short)1);
    BitConverter.TryWriteBytes(s.Slice(24), sampleRate);
    BitConverter.TryWriteBytes(s.Slice(28), sampleRate * 2);
    BitConverter.TryWriteBytes(s.Slice(32), (short)2);
    BitConverter.TryWriteBytes(s.Slice(34), (short)16);
    "data"u8.CopyTo(s.Slice(36));
    BitConverter.TryWriteBytes(s.Slice(40), dataSize);
    for (var i = 0; i < samples; i++)
    {
        var v = (short)(Math.Sin(2 * Math.PI * frequency * i / sampleRate) * short.MaxValue * 0.5);
        BitConverter.TryWriteBytes(s.Slice(44 + i * 2, 2), v);
    }
    return bytes;
}
