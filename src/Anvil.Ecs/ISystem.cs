using Anvil;

namespace Anvil.Ecs;

/// <summary>A game system: one update per frame over the world.</summary>
public interface ISystem
{
    void Update(World world, in TimeInfo time);
}
