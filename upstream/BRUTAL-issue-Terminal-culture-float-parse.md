# Console terminal parses float arguments with the current culture — `gravity -3.7` silently becomes -37 on comma-decimal locales

**TL;DR:** `TerminalCommand.TryParse` converts typed arguments with `Convert.ChangeType(arg, type)` and no `IFormatProvider`, so numeric tokens parse under the thread's **current culture** — on comma-decimal locales (e.g. `en-ID`, `de-DE`) the command `gravity -3.7` silently passes **-37** to the handler. Verified in source (`TerminalCommand.cs:131`) and reproduced on this machine (`en-ID`, decimal separator `,`). Suggested fix is one line: `Convert.ChangeType(arg, type, CultureInfo.InvariantCulture)`.

## Summary

The in-game console's `[TerminalAction]` typed-argument pipeline is a great feature — declaring `void Gravity(float y = -9.81f)` and having the terminal parse `gravity -3.7` for you is exactly what we want. The argument conversion, however, is culture-sensitive: command input is inherently machine-format-independent (a player typing `gravity -3.7` means -3.7 everywhere), but the conversion honours the OS locale, so the same command line means different things on different machines.

The worst part is that the failure is **silent**: `-3.7` becomes `-37` with no error, and only "looks wrong" in the simulation. On other inputs it throws `TerminalInterfaceException` ("Failed to parse command argument"). Both behaviours are locale-dependent; neither is what the command author intended.

## Environment

| Item | Value |
| --- | --- |
| Affected package | `Ahwoo.Brutal.ImGui.Abstractions` **2026.10.3** (pin from `samples/Hello/HelloImGuiAbstractions.cs`) |
| .NET SDK | 10.0.102 |
| OS | macOS 27.2.1, arm64 (Apple silicon) |
| Thread culture at reproduction | `en-ID` (number decimal separator `,`) |

## Reproduction

1. Register any command with a `float`/`double` parameter, as in `samples/Hello/HelloImGuiAbstractions.cs`:

   ```csharp
   [TerminalAction("gravity", "Set gravity Y in m/s^2: gravity <y>")]
   void GravityCommand(float y = -9.81f) => Log.Info($"y={y}");
   ```

2. On a comma-decimal locale (`en-ID`, `de-DE`, `id-ID`, …), submit:

   ```
   gravity -3.7
   ```

3. The handler receives **y = -37**, not -3.7.

The mechanism can also be seen without the console at all — this is the exact conversion `TryParse` performs (`Convert.ChangeType(arg, type)` with no provider). Run under `en-ID` on this machine (verified):

```text
CurrentCulture: en-ID, decimal sep: ','
Convert.ChangeType("-3.7", typeof(float))  ->  -37
Convert.ChangeType(..., InvariantCulture)  ->  -3,7
float.TryParse(InvariantCulture)          ->  -3,7
```

(Output lines are reproduced byte-exactly; the last two show the value `-3.7` *rendered in the locale's display format* — the value is correct, the first line's `-37` is not.)

## Expected vs Actual

**Expected:** `gravity -3.7` passes `-3.7f` to the command, on every locale. Command-line tokens are written in the universal format (`.` as the decimal mark) regardless of the user's OS language.

**Actual:** on comma-decimal locales the token `-3.7` converts to **-37** (silent, wrong value); other tokens (e.g. `1,5` vs `1.5`) throw `TerminalInterfaceException("Failed to parse command argument: ...")` depending on locale. On `.`-decimal locales everything works, which is why this is easy to miss in development.

## Source evidence (verified)

`Brutal.ImGui.Abstractions/ConsoleWindow/Terminal/TerminalCommand.cs`, lines 119–137:

```csharp
            var arg = args[i];

            TryParse(arg, definition.Type, out outArg);
        }
    }

    private static void TryParse(string arg, Type type, out object value)
    {
        // TODO: Add specific cases that we want to handle with our own parsing logic - e.g. vectors

        try
        {
            value = Convert.ChangeType(arg, type);
        }
        catch
        {
            throw new TerminalInterfaceException($"Failed to parse command argument: {arg} to type: {type.Name}.");
        }
    }
```

`Convert.ChangeType(object, Type)` converts through `IConvertible` with a **null** format provider, i.e. `CultureInfo.CurrentCulture` — so `ToSingle`/`ToDouble`/`ToDateTime` all parse locale-agnostically only if the locale happens to agree with the typed text. The types that go through this path are all primitives, `string` and `DateTime` (see `TypeIsSupported`, line 183: `// Convert.ChangeType() supports primitives, strings, and DateTime`).

## Diagnosis

- `Convert.ChangeType(arg, type)` (line 131) has no `IFormatProvider` overload argument → current-culture parsing.
- In comma-decimal cultures `.` is a **group separator**, so `"-3.7"` reads as -37; in `.`-decimal cultures it reads as -3.7. Same code, same input, different result.
- `DateTime` parameters have the same class of problem (locale date formats).
- The TODO at line 127 (`Add specific cases that we want to handle with our own parsing logic`) anticipates exactly this kind of custom parsing — numeric tokens are the first case worth handling.

## Suggested fix

Minimal (one line, keeps the generic path):

```csharp
value = Convert.ChangeType(arg, type, CultureInfo.InvariantCulture);
```

That overload exists (`Convert.ChangeType(object, Type, IFormatProvider)`) and keeps `Convert.ChangeType`'s primitive coverage while making numeric (and date) parsing locale-independent — which matches what a typed command line actually is.

Alternatively (and this aligns with the TODO at line 127): handle numeric primitives explicitly with `float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out ...)` and friends, falling back to `Convert.ChangeType` for the rest. Either way, command input should parse as written, independent of the OS locale; display formatting can still use the current culture.

## Workaround

Until fixed, command authors can take the token as `string` and parse it themselves:

```csharp
[TerminalAction("gravity", "Set gravity Y in m/s^2: gravity <y>")]
void GravityCommand(string y = "-9.81")
{
    if (!float.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out var gy))
        return; // bad token
    ...
}
```

(This is what our engine's `gravity` command does.) `ArgParseMode.Unparsed` (single-string mode) also avoids the converter, at the cost of manual splitting/parsing.

---

Thank you for BRUTAL — the console/terminal abstractions saved us real work, and this is the one rough edge we hit while wiring them into our engine. This report joins two others filed from the same project (the `VertexInput` NativeAOT trimming bug and the `Brutal.Gltf` reflection-JSON limitation).
