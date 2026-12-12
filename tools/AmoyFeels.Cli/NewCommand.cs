using System.Text;

namespace AmoyFeels.Editor.Cli;

internal static class NewCommand
{
    public static int Run(string[] args)
    {
        string? name = null;
        string? dir = null;
        string? sdkVersion = null;
        var force = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--dir" or "-o" when i + 1 < args.Length:
                    dir = args[++i];
                    break;
                case "--sdk" when i + 1 < args.Length:
                    sdkVersion = args[++i];
                    break;
                case "--force" or "-f":
                    force = true;
                    break;
                case "-h" or "--help":
                    Console.WriteLine("Usage: amoyfeels new <Name> [--dir <path>] [--sdk <version>] [--force]");
                    return 0;
                default:
                    if (args[i].StartsWith('-'))
                    {
                        Console.Error.WriteLine($"amoyfeels new: unknown option '{args[i]}'");
                        return 2;
                    }
                    name ??= args[i];
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            Console.Error.WriteLine("amoyfeels new: missing project <Name>");
            Console.Error.WriteLine("Usage: amoyfeels new <Name> [--dir <path>] [--sdk <version>] [--force]");
            return 2;
        }

        var sdkRoot = SdkLocator.FindSdkRoot();
        sdkVersion ??= SdkLocator.LatestVersion(sdkRoot) ?? Program.CliVersion();

        var safeId = ToSafeIdentifier(name);
        var gameClass = safeId.EndsWith("Game", StringComparison.Ordinal) ? safeId : safeId + "Game";
        var targetDir = Path.GetFullPath(dir ?? Path.Combine(Environment.CurrentDirectory, name));

        if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any() && !force)
        {
            Console.Error.WriteLine($"amoyfeels new: target directory '{targetDir}' is not empty (pass --force to overwrite)");
            return 1;
        }

        Directory.CreateDirectory(targetDir);

        var csprojPath = Path.Combine(targetDir, $"{safeId}.csproj");
        var gamePath = Path.Combine(targetDir, $"{gameClass}.cs");
        var gitignorePath = Path.Combine(targetDir, ".gitignore");
        var readmePath = Path.Combine(targetDir, "README.md");

        File.WriteAllText(csprojPath, BuildCsproj(safeId, name, sdkVersion));
        File.WriteAllText(gamePath, BuildGameCs(safeId, gameClass, name));
        File.WriteAllText(gitignorePath, BuildGitignore());
        File.WriteAllText(readmePath, BuildReadme(name, safeId, sdkVersion));

        Console.WriteLine($"Created AmoyFeels project '{name}' (SDK {sdkVersion})");
        Console.WriteLine($"  {csprojPath}");
        Console.WriteLine($"  {gamePath}");
        Console.WriteLine($"  {gitignorePath}");
        Console.WriteLine($"  {readmePath}");
        Console.WriteLine();
        Console.WriteLine("Next steps:");
        Console.WriteLine($"  cd \"{targetDir}\"");
        Console.WriteLine("  amoyfeels run");
        return 0;
    }

    private static string ToSafeIdentifier(string raw)
    {
        var sb = new StringBuilder();
        var upperNext = true;
        foreach (var ch in raw)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(upperNext ? char.ToUpperInvariant(ch) : ch);
                upperNext = false;
            }
            else
            {
                upperNext = true;
            }
        }
        if (sb.Length == 0 || !char.IsLetter(sb[0]))
            sb.Insert(0, "MyGame");
        return sb.ToString();
    }

    private static string XmlEscape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string BuildCsproj(string safeId, string displayName, string sdkVersion) =>
        $$"""
        <Project Sdk="Microsoft.NET.Sdk">

          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
            <LangVersion>latest</LangVersion>
            <IsAotCompatible>true</IsAotCompatible>
            <RootNamespace>{{safeId}}</RootNamespace>
            <Description>{{XmlEscape(displayName)}} — built with AmoyFeels Engine.</Description>
            <AmoyFeelsVersion>{{XmlEscape(sdkVersion)}}</AmoyFeelsVersion>
          </PropertyGroup>

          <ItemGroup>
            <PackageReference Include="AmoyFeels.Hosting" Version="$(AmoyFeelsVersion)" />
            <PackageReference Include="AmoyFeels.Generator" Version="$(AmoyFeelsVersion)" PrivateAssets="all" />
            <PackageReference Include="AmoyFeels.VulkanMac" Version="$(AmoyFeelsVersion)" Condition="$([MSBuild]::IsOSPlatform('OSX'))" />
          </ItemGroup>

        </Project>
        """;

    private static string BuildGameCs(string safeId, string gameClass, string displayName)
    {
        var escapedTitle = displayName.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $$"""
        using AmoyFeels;

        namespace {{safeId}};

        /// <summary>
        /// Entry point is source-generated by AmoyFeels.Generator — no Program.cs needed.
        /// Engine frame order: FixedUpdate (60 Hz) -> Update -> Draw.
        /// </summary>
        public sealed class {{gameClass}} : Game
        {
            private OrthoCamera2D _camera = null!;
            private ShapeBatch _shapes = null!;
            private (FontAtlas Font, Texture2D Tex) _text;
            private string? _shotPath;
            private FrameCapture? _shot;
            private int _frames;

            public {{gameClass}}()
                : base("{{escapedTitle}}", 1280, 720, resizable: true)
            {
            }

            protected override void Initialize()
            {
                _camera = new OrthoCamera2D
                {
                    Position = new float2(640, 360),
                    Zoom = 1f,
                    PixelPerfect = false,
                    ViewSize = new float2(1280, 720),
                };
                _shapes = new ShapeBatch(Renderer);

                var fontPath = SystemFont.FindSystemFont()
                    ?? throw new InvalidOperationException("No system font found.");
                var font = new FontAtlas(fontPath, 16);
                _text = (font, Renderer.CreateTexture2D(font.Width, font.Height, font.Rgba));

                _shotPath = Environment.GetEnvironmentVariable("AMOYFEELS_SHOT");
            }

            protected override void Update(TimeInfo time)
            {
                _frames++;
                if (Input.Pressed(Key.Escape)) Window.RequestClose();
                if (Input.Pressed(Key.F1)) Settings.Toggle();

                if (_shot is not null)
                {
                    _shot.SavePng(_shotPath!);
                    Window.RequestClose();
                    _shot = null;
                }
            }

            protected override void Draw()
            {
                Renderer.Begin2D(_camera);
                _shapes.Circle(new float2(640, 330), 48, new Color(0.97f, 0.78f, 0.28f), 32, layer: 1);
                DrawText("Hello from {{escapedTitle}}!", new float2(500, 430), new Color(0.8f, 0.9f, 1f));
                Renderer.End2D();

                if (_shotPath is not null && _shot is null && _frames == 30)
                    _shot = Renderer.CaptureFrame();
            }

            private void DrawText(string text, float2 topLeft, Color color)
            {
                var layout = TextLayout.Layout(_text.Font, text, new float2(0, 0), 0, color);
                foreach (var q in layout.Quads)
                {
                    Renderer.DrawSprite(_text.Tex, new Sprite2D
                    {
                        Position = new float2(topLeft.X + q.Position.X, topLeft.Y - q.Position.Y),
                        Size = q.Size,
                        Color = q.Color,
                        UvMin = q.UvMin,
                        UvMax = q.UvMax,
                        Layer = 2,
                    });
                }
            }

            public override void Dispose()
            {
                _text.Font?.Dispose();
                base.Dispose();
            }
        }
        """;
    }

    private static string BuildGitignore() =>
        """
        bin/
        obj/
        _publish/
        .idea/
        .vs/
        *.user
        crash-reports/
        .DS_Store
        """;

    private static string BuildReadme(string displayName, string safeId, string sdkVersion) =>
        $"""
        # {displayName}

        Built with **AmoyFeels Engine** (SDK `{sdkVersion}`).

        ## Run

        ```bash
        amoyfeels run
        # or: dotnet run
        ```

        - Press `F1` to open the built-in Settings overlay.
        - Press `Esc` to exit.
        - Headless screenshot: `AMOYFEELS_SHOT=/tmp/{safeId.ToLowerInvariant()}.png dotnet run`

        ## Ship (Hardened NativeAOT)

        ```bash
        amoyfeels ship
        ```
        """;
}
