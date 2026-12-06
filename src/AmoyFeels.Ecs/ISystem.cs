using AmoyFeels;

namespace AmoyFeels;

/// <summary>A game system: one update per frame over the world.</summary>
public interface ISystem
{
    void Update(World world, in TimeInfo time);
}
