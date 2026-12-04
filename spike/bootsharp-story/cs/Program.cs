using Bootsharp;
using Bootsharp.Inject;
using Microsoft.Extensions.DependencyInjection;

[assembly: Export(typeof(AmoyFeels.Spike.StoryWasm.StoryApi))]

namespace AmoyFeels.Spike.StoryWasm;

/// <summary>
/// Entry point. RunBootsharp() initializes the generated export module
/// (the exported class must be registered as a handler in the container).
/// </summary>
public static partial class Program
{
    public static void Main()
    {
        new ServiceCollection()
            .AddBootsharp()
            .AddSingleton<StoryApi>()
            .BuildServiceProvider()
            .RunBootsharp();
    }
}
