/*
 * MusicSmoke
 *
 * Smoke test for the M7-2 audio upgrade: volume busses + music playback (loops, fades).
 * Part 1 (pure, always runs): AudioBusses math and the MusicPlayer.FadeGain seam.
 * Part 2 (device): loops a short synthesised WAV through MusicPlayer, drives the fade
 * state machine from Update deltas (seconds), and checks pause/resume, bus gains,
 * looping past the clip length, fade-out stop and the fade-out-then-play transition.
 * If no audio device exists, prints the message and exits 0 with SKIPPED (part 1 has
 * already asserted by then).
 */
#:project ../src/AmoyFeels.Audio/AmoyFeels.Audio.csproj

using System.Buffers.Binary;
using AmoyFeels.Audio;

var checks = 0;
var failed = 0;

void Check(bool ok, string name)
{
    checks++;
    if (ok)
    {
        Console.WriteLine($"ok   {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"FAIL {name}");
    }
}

// ---- Part 1: bus math + fade seam (no device needed) ----

var busses = new AudioBusses();
Check(Math.Abs(busses.Effective(1f, AudioBus.Sfx) - 1f) < 1e-6, "bus: default effective gain is 1.0");
busses.SetVolume(AudioBus.Sfx, 0.5f);
Check(Math.Abs(busses.Effective(1f, AudioBus.Sfx) - 0.5f) < 1e-6, "bus: sfx 0.5 -> effective 0.5");
busses.SetVolume(AudioBus.Master, 0.5f);
Check(Math.Abs(busses.Effective(1f, AudioBus.Sfx) - 0.25f) < 1e-6, "bus: sfx 0.5 x master 0.5 -> 0.25");
busses.SetVolume(AudioBus.Sfx, 2f);
Check(Math.Abs(busses.GetVolume(AudioBus.Sfx) - 1f) < 1e-6, "bus: volume clamps at 1");
busses.SetVolume(AudioBus.Sfx, -1f);
Check(Math.Abs(busses.GetVolume(AudioBus.Sfx) - 0f) < 1e-6, "bus: volume clamps at 0");
busses.SetVolume(AudioBus.Sfx, 0.5f);
busses.SetVolume(AudioBus.Master, 1f);

Check(Math.Abs(MusicPlayer.FadeGain(0f, 1f, 0.5f, 1f) - 0.5f) < 1e-6, "fade: in at half = 0.5");
Check(Math.Abs(MusicPlayer.FadeGain(1f, 0f, 0.25f, 1f) - 0.75f) < 1e-6, "fade: out at quarter = 0.75");
Check(Math.Abs(MusicPlayer.FadeGain(0f, 1f, 5f, 1f) - 1f) < 1e-6, "fade: clamps at duration");
Check(Math.Abs(MusicPlayer.FadeGain(0f, 1f, 0f, 0f) - 1f) < 1e-6, "fade: zero duration snaps to target");
Check(Math.Abs(MusicPlayer.FadeGain(0.25f, 1f, 0.5f, 1f) - 0.625f) < 1e-6, "fade: partial-start ramp = 0.625");

Console.WriteLine($"part 1 (pure): {checks} checks, {failed} failed");

// ---- Part 2: device round-trip ----

var wavPath = Path.Combine(Path.GetTempPath(), $"amoyfeels-music-smoke-{Guid.NewGuid():N}.wav");
File.WriteAllBytes(wavPath, MakeWav(440f, 0.5f));

MusicPlayer music;
try
{
    music = new MusicPlayer(busses);
}
catch (InvalidOperationException ex)
{
    Console.WriteLine(ex.Message);
    Console.WriteLine("MusicSmoke SKIPPED (no device)");
    File.Delete(wavPath);
    return;
}

using (music)
{
    // Play with a fade-in; fades advance only through Update deltas (clock-agnostic).
    music.Play(wavPath, loop: true, fadeInSeconds: 0.2f);
    Check(music.IsPlaying, "music: playing immediately after Play");
    Check(Math.Abs(music.EffectiveGain()) < 1e-6, "music: fade-in starts at gain 0");
    music.Update(0.1f);
    Check(Math.Abs(music.EffectiveGain() - 0.5f) < 1e-6, "music: mid fade-in gain 0.5");
    music.Update(0.2f);
    Check(Math.Abs(music.EffectiveGain() - 1f) < 1e-6, "music: fade-in complete, gain 1.0");

    // Bus gains reach music through the shared table.
    music.SetBusVolume(AudioBus.Music, 0.5f);
    Check(Math.Abs(music.EffectiveGain() - 0.5f) < 1e-6, "music: music bus 0.5 -> gain 0.5");
    Check(Math.Abs(music.GetBusVolume(AudioBus.Music) - 0.5f) < 1e-6, "music: GetBusVolume round-trips");
    music.SetBusVolume(AudioBus.Music, 1f);

    // Looping: the clip is 0.5 s; after 1.0 s of updates it must still be playing (looped).
    music.Update(1.0f);
    Check(music.IsPlaying, "music: still playing after 2x clip length (loops)");

    // Pause / resume.
    music.Pause();
    Check(music.IsPaused && !music.IsPlaying, "music: paused");
    music.Resume();
    Check(music.IsPlaying && !music.IsPaused, "music: resumed");

    // Fade-out stop: still audible mid-fade, silent after.
    music.Stop(0.2f);
    music.Update(0.1f);
    Check(music.IsPlaying, "music: still playing mid fade-out");
    Check(Math.Abs(music.EffectiveGain() - 0.5f) < 1e-6, "music: mid fade-out gain 0.5");
    music.Update(0.2f);
    Check(!music.IsPlaying, "music: stopped after fade-out");

    // Transition: Play while playing = fade the old out, then start the new track.
    music.Play(wavPath, loop: true, fadeInSeconds: 0.1f);
    music.Update(0.15f); // finish the fade-in
    Check(music.IsPlaying, "music: second play active");
    music.Play(wavPath, loop: true, fadeInSeconds: 0.1f);
    Check(music.IsPlaying, "music: transition keeps music audible");
    music.Update(MusicPlayer.TrackTransitionFadeSeconds + 0.2f);
    Check(music.IsPlaying, "music: transition completed to the new track");

    // Volume property reaches the gain (after the new track finishes its fade-in).
    music.Update(0.2f);
    music.Volume = 0.5f;
    Check(Math.Abs(music.EffectiveGain() - 0.5f) < 1e-6, "music: Volume 0.5 -> gain 0.5");

    // SetLoopPoints is a documented v1 no-op — it must at least be callable.
    music.SetLoopPoints(0.1f, 0.4f);
    Check(true, "music: SetLoopPoints callable (v1 documented no-op)");

    music.Stop(0f);
    Check(!music.IsPlaying, "music: hard stop");
}

File.Delete(wavPath);

Console.WriteLine($"{checks} checks total, {failed} failed");
if (failed == 0)
    Console.WriteLine("MusicSmoke OK");
else
    Environment.ExitCode = 1;

// ---- helpers ----

byte[] MakeWav(float frequencyHz, float seconds)
{
    var sampleRate = 44100;
    var count = (int)(sampleRate * seconds);
    var pcm = new byte[count * 2];
    for (var i = 0; i < count; i++)
    {
        var s = (short)(Math.Sin(2 * Math.PI * frequencyHz * i / sampleRate) * short.MaxValue * 0.5);
        BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2, 2), s);
    }

    var wav = new byte[44 + pcm.Length];
    var w = wav.AsSpan();
    "RIFF"u8.CopyTo(w);
    BinaryPrimitives.WriteInt32LittleEndian(w[4..], 36 + pcm.Length);
    "WAVE"u8.CopyTo(w[8..]);
    "fmt "u8.CopyTo(w[12..]);
    BinaryPrimitives.WriteInt32LittleEndian(w[16..], 16);
    BinaryPrimitives.WriteInt16LittleEndian(w[20..], 1); // PCM
    BinaryPrimitives.WriteInt16LittleEndian(w[22..], 1); // mono
    BinaryPrimitives.WriteInt32LittleEndian(w[24..], sampleRate);
    BinaryPrimitives.WriteInt32LittleEndian(w[28..], sampleRate * 2);
    BinaryPrimitives.WriteInt16LittleEndian(w[32..], 2);
    BinaryPrimitives.WriteInt16LittleEndian(w[34..], 16);
    "data"u8.CopyTo(w[36..]);
    BinaryPrimitives.WriteInt32LittleEndian(w[40..], pcm.Length);
    pcm.CopyTo(wav[44..]);
    return wav;
}
