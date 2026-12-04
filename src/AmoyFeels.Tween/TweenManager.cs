namespace AmoyFeels.Tween;

/// <summary>
/// Owns and ticks a set of <see cref="Tween"/>s. Removes tweens one frame after they die;
/// <see cref="Update"/> is allocation-free at steady state.
/// </summary>
public sealed class TweenManager
{
    readonly List<Tween> _tweens = [];

    /// <summary>Number of tweens still alive.</summary>
    public int AliveCount
    {
        get
        {
            var count = 0;
            foreach (var tween in _tweens)
            {
                if (tween.IsAlive)
                    count++;
            }
            return count;
        }
    }

    /// <summary>Adds an existing tween and returns it.</summary>
    public Tween Add(Tween tween)
    {
        ArgumentNullException.ThrowIfNull(tween);
        _tweens.Add(tween);
        return tween;
    }

    /// <summary>Convenience: creates a tween, adds it and returns it.</summary>
    public Tween Add(Action<float> setter, float from, float to, float duration, EaseKind ease = EaseKind.Linear) =>
        Add(new Tween(setter, from, to, duration, ease));

    /// <summary>
    /// Advances every tween by <paramref name="delta"/> seconds and reaps the dead ones.
    /// Returns how many tweens completed during THIS call (cancelled tweens are reaped
    /// but never counted).
    /// </summary>
    public int Update(float delta)
    {
        var completed = 0;
        for (var i = _tweens.Count - 1; i >= 0; i--)
        {
            var tween = _tweens[i];
            tween.Update(delta);
            if (tween.Completed)
                completed++;
            if (!tween.IsAlive)
                _tweens.RemoveAt(i);
        }
        return completed;
    }

    /// <summary>Cancels every tween without firing completions, and empties the list.</summary>
    public void KillAll()
    {
        foreach (var tween in _tweens)
            tween.Cancel();
        _tweens.Clear();
    }
}
