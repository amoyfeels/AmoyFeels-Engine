using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace AmoyFeels.Generator;

/// <summary>
/// Generates the program entry point so a game never needs a <c>Program.cs</c> —
/// "a game is a class". The convention: exactly one top-level, non-abstract,
/// non-generic class derives from <c>AmoyFeels.Game</c> and has a public parameterless
/// constructor; the generator emits a
/// <c>Main</c> that hands control to <c>AmoyFeels.Game.Run&lt;TGame&gt;</c>.
///
/// Escape hatch: the moment the compilation has its own entry point (a hand-written
/// <c>Program.cs</c>, top-level statements, or an explicit <c>/main</c>), generation
/// stands down silently — the game author owns the entry.
///
/// Quiet by default: if the compilation does not even reference <c>AmoyFeels.Game</c>,
/// the generator does nothing and says nothing. Deterministic: the same compilation
/// always produces byte-identical output (no timestamps, sorted diagnostics).
/// </summary>
[Generator]
public sealed class EntryPointGenerator : IIncrementalGenerator
{
    private const string GameTypeMetadataName = "AmoyFeels.Game";
    private const string GeneratedClassName = "AmoyFeelsGeneratedEntry";

    private static readonly DiagnosticDescriptor NoGameClass = new(
        id: "AMOY001",
        title: "No eligible game class",
        messageFormat: "AmoyFeels can generate the entry point but found no eligible game class. " +
            "Write exactly one top-level, non-abstract, non-generic class deriving from AmoyFeels.Game " +
            "(e.g. `public class MyGame : Game` with a public parameterless constructor), or write your own Program.cs to own the entry point yourself.",
        category: "AmoyFeels",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor MultipleGameClasses = new(
        id: "AMOY002",
        title: "Multiple game classes",
        messageFormat: "AmoyFeels generates the entry point for exactly ONE game class, but found {0}. " +
            "Keep one game class, or write your own Program.cs — generation stands down when an entry point exists.",
        category: "AmoyFeels",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    /// <summary>One candidate: the class's fully-qualified name and its source location.</summary>
    private sealed class GameClassInfo
    {
        public GameClassInfo(string fullyQualified, Location location)
        {
            FullyQualified = fullyQualified;
            Location = location;
        }

        public string FullyQualified { get; }

        public Location Location { get; }
    }

    /// <summary>Registers the convention scan and the entry-point emission.</summary>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Candidate syntax: any class with a base list could inherit the game type.
        var candidates = context.SyntaxProvider.CreateSyntaxProvider(
            predicate: static (node, _) => node is ClassDeclarationSyntax cls && cls.BaseList is not null,
            transform: static (ctx, cancellationToken) => Transform(ctx, cancellationToken))
            .Where(static info => info is not null);

        var inputs = candidates.Collect().Combine(context.CompilationProvider);

        context.RegisterSourceOutput(inputs, static (spc, source) => Execute(spc, source.Left, source.Right));
    }

    private static GameClassInfo? Transform(GeneratorSyntaxContext context, System.Threading.CancellationToken cancellationToken)
    {
        var gameType = context.SemanticModel.Compilation.GetTypeByMetadataName(GameTypeMetadataName);
        if (gameType is null)
            return null;

        if (context.Node is not ClassDeclarationSyntax cls)
            return null;

        if (context.SemanticModel.GetDeclaredSymbol(cls, cancellationToken) is not INamedTypeSymbol symbol)
            return null;

        if (!IsEligible(symbol) || !DerivesFrom(symbol, gameType))
            return null;

        var name = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var location = cls.Identifier.GetLocation();
        return new GameClassInfo(name, location);
    }

    /// <summary>The eligible shape: a top-level, non-abstract, non-generic class with a public parameterless constructor.</summary>
    private static bool IsEligible(INamedTypeSymbol symbol) =>
        symbol.TypeKind == TypeKind.Class
        && !symbol.IsAbstract
        && !symbol.IsGenericType
        && symbol.ContainingType is null
        && symbol.InstanceConstructors.Any(static constructor =>
            constructor.DeclaredAccessibility == Accessibility.Public && constructor.Parameters.Length == 0);

    private static bool DerivesFrom(INamedTypeSymbol symbol, INamedTypeSymbol baseType)
    {
        for (var current = symbol.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
                return true;
        }

        return false;
    }

    private static void Execute(
        SourceProductionContext context,
        ImmutableArray<GameClassInfo?> candidates,
        Compilation compilation)
    {
        // Only generate an entry point for executable projects, never class libraries.
        if (compilation.Options.OutputKind is not (OutputKind.ConsoleApplication or OutputKind.WindowsApplication))
            return;

        // Escape hatch first: an existing entry point disables generation entirely.
        if (compilation.GetEntryPoint(context.CancellationToken) is not null)
            return;

        // Quiet when the engine is not even referenced (a plain library project).
        if (compilation.GetTypeByMetadataName(GameTypeMetadataName) is null)
            return;

        var games = candidates
            .Where(static c => c is not null)
            .Select(static c => c!)
            .GroupBy(static c => c.FullyQualified)
            .Select(static g => g.First())
            .OrderBy(static c => c.FullyQualified, System.StringComparer.Ordinal)
            .ToList();

        if (games.Count == 0)
        {
            context.ReportDiagnostic(Diagnostic.Create(NoGameClass, Location.None));
            return;
        }

        if (games.Count > 1)
        {
            var names = string.Join(", ", games.Select(static g => g.FullyQualified));
            foreach (var game in games)
                context.ReportDiagnostic(Diagnostic.Create(MultipleGameClasses, game.Location, names));
            return;
        }

        var source = Emit(games[0].FullyQualified);
        context.AddSource(GeneratedClassName + ".g.cs", SourceText.From(source, Encoding.UTF8));
    }

    /// <summary>The generated entry — byte-for-byte deterministic, greppable, commented.</summary>
    private static string Emit(string gameFullyQualified) =>
        "// <auto-generated>\n" +
        "// AmoyFeels entry point — generated from " + gameFullyQualified + ". No Program.cs needed.\n" +
        "// Generated by AmoyFeels.Generator — do not edit. Escape hatch: write your own Main\n" +
        "// (Program.cs or top-level statements) and this generator stands down automatically.\n" +
        "// </auto-generated>\n" +
        "#nullable enable\n" +
        "internal static class " + GeneratedClassName + "\n" +
        "{\n" +
        "    [global::System.STAThread]\n" +
        "    private static int Main(string[] args)\n" +
        "        => global::AmoyFeels.Game.Run<" + gameFullyQualified + ">(args);\n" +
        "}\n";
}
