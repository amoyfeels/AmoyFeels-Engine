// AmoyFeels.Audio — how a MusicPlayer treats its playlist.
//
// Single: one track loops forever (the classic v1 behaviour).
// Queue:  the playlist advances when a track ends and wraps at the end.
// Once:   the playlist advances and stops after the last track.

namespace AmoyFeels.Audio;

/// <summary>Playlist behaviour for <see cref="MusicPlayer"/> queue playback.</summary>
public enum MusicLoopMode
{
    /// <summary>One track, looping forever. <see cref="MusicPlayer.Next"/> still works.</summary>
    Single,

    /// <summary>Advances on track end; wraps to the first track at the end (endless).</summary>
    Queue,

    /// <summary>Advances on track end; stops after the last track.</summary>
    Once,
}
