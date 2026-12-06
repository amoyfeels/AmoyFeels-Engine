/*
 * AudioSmoke
 *
 * Smoke test for AmoyFeels.Audio: opens the default device, plays a short 440 Hz beep
 * (intended to be audible on the speakers), positions the listener, round-trips a
 * synthesised 16-bit mono PCM WAV through LoadWav, stops everything and disposes.
 * If no audio device exists, prints the message and exits 0 with SKIPPED.
 * (M7-2: regression target for the bus-system changes in AudioPlayer.)
 */
#:project ../src/AmoyFeels.Audio/AmoyFeels.Audio.csproj

using System.Buffers.Binary;
using AmoyFeels.Audio;
using AmoyFeels.Numerics;

AudioPlayer player;
try
{
    player = new AudioPlayer();
}
catch (InvalidOperationException ex)
{
    Console.WriteLine(ex.Message);
    Console.WriteLine("AudioSmoke SKIPPED (no device)");
    return;
}

using (player)
{
    var beep = player.LoadTone(440, 0.4f);
    player.SetListener(new float3(0, 0, 0), new float3(0, 0, -1));
    player.Play(beep);
    Console.WriteLine("Playing 440 Hz beep (0.4 s)...");
    Thread.Sleep(700);

    var wavSound = player.LoadWav(MakeWav(880, 0.2f));
    player.Play(wavSound, 0.8f);
    Console.WriteLine("Playing 880 Hz WAV beep (0.2 s)...");
    Thread.Sleep(500);

    player.StopAll();
    var third = player.LoadTone(220, 0.1f);
    player.Play(third);
    Thread.Sleep(250);
}

Console.WriteLine("AudioSmoke OK");

static byte[] MakeWav(float frequency, float seconds)
{
    // Minimal 16-bit mono PCM RIFF/WAVE, synthesised inline (no external file).
    const int sampleRate = 44_100;
    var sampleCount = (int)(sampleRate * seconds);
    var dataSize = sampleCount * 2;
    var bytes = new byte[44 + dataSize];
    var s = bytes.AsSpan();

    "RIFF"u8.CopyTo(s);
    BinaryPrimitives.WriteInt32LittleEndian(s.Slice(4), 36 + dataSize);
    "WAVE"u8.CopyTo(s.Slice(8));
    "fmt "u8.CopyTo(s.Slice(12));
    BinaryPrimitives.WriteInt32LittleEndian(s.Slice(16), 16);   // fmt chunk size
    BinaryPrimitives.WriteInt16LittleEndian(s.Slice(20), 1);    // PCM
    BinaryPrimitives.WriteInt16LittleEndian(s.Slice(22), 1);    // mono
    BinaryPrimitives.WriteInt32LittleEndian(s.Slice(24), sampleRate);
    BinaryPrimitives.WriteInt32LittleEndian(s.Slice(28), sampleRate * 2); // byte rate
    BinaryPrimitives.WriteInt16LittleEndian(s.Slice(32), 2);    // block align
    BinaryPrimitives.WriteInt16LittleEndian(s.Slice(34), 16);   // bits per sample
    "data"u8.CopyTo(s.Slice(36));
    BinaryPrimitives.WriteInt32LittleEndian(s.Slice(40), dataSize);

    for (var i = 0; i < sampleCount; i++)
        BinaryPrimitives.WriteInt16LittleEndian(
            s.Slice(44 + i * 2),
            (short)(Math.Sin(2 * Math.PI * frequency * i / sampleRate) * short.MaxValue * 0.5));

    return bytes;
}
