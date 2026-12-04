using AmoyFeels;

namespace AmoyFeels.Ecs;

/// <summary>Runs registered systems in registration order, once per update.</summary>
public sealed class SystemScheduler
{
    private readonly List<ISystem> _systems = new();

    public void Add(ISystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        _systems.Add(system);
    }

    public void Update(World world, in TimeInfo time)
    {
        ArgumentNullException.ThrowIfNull(world);
        foreach (var system in _systems)
            system.Update(world, in time);
    }
}
