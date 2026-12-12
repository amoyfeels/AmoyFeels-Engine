#:project ../../src/AmoyFeels.UI/AmoyFeels.UI.csproj

using System.Diagnostics;
using AmoyFeels;
using AmoyFeels.UI;
/*
 * ValueSmoke
 *
 * Headless smoke for the reactive core: Value<T> ("change when value changed") and the
 * widget bindings built on it. Pure CPU, deterministic — the UI sections drive fields
 * directly (no UiContext needed); the button toggle is covered by SettingsScreenSmoke.
 */

var failures = 0;
var checks = 0;

void Require(bool ok, string what)
{
    checks++;
    Console.WriteLine((ok ? "  ok: " : "  FAIL: ") + what);
    if (!ok)
        failures++;
}

// ---- 1) the law: a NEW value notifies, an EQUAL value never does -----------------
{
    var v = new Value<int>(0);
    var fired = new List<int>();
    using var sub = v.Changed(x => fired.Add(x));

    v.Current = 5;
    v.Current = 5;      // same value — nothing happens
    v.Current = 6;
    Require(fired.SequenceEqual([5, 6]), "set notifies (5, 6) — the equal set is silent");

    v.Current = 6;
    Require(fired.Count == 2, "same-value set fires NOTHING (exact count 2)");

    sub.Dispose();
    v.Current = 7;
    Require(fired.Count == 2, "disposed listener never fires again");
    sub.Dispose();      // double dispose is safe
    Require(true, "double dispose is safe");
}

// ---- 2) a listener disposed DURING a notify never fires (alive-listener) --------
{
    var v = new Value<int>(0);
    var first = 0;
    var second = 0;
    IDisposable? secondSub = null;
    using var firstSub = v.Changed(_ => { first++; secondSub?.Dispose(); });
    secondSub = v.Changed(_ => second++);
    v.Current = 1;
    Require(first == 1 && second == 0, "listener disposed mid-notify never fires");
}

// ---- 3) two-way bind: converges in one step each way — no ping-pong --------------
{
    var a = new Value<float>(1f);
    var b = new Value<float>(2f);
    var fa = 0;
    var fb = 0;
    using var ca = a.Changed(_ => fa++);
    using var cb = b.Changed(_ => fb++);
    using var bind = a.BindTo(b);

    a.Current = 5f;
    Require(a.Current == 5f && b.Current == 5f, "bind carries the change both ways");
    Require(fa == 1 && fb == 1, "one event per side — the equal rule kills the loop");

    b.Current = 7f;
    Require(a.Current == 7f && b.Current == 7f, "reverse direction carries too");
    Require(fa == 2 && fb == 2, "still exactly one event per side (no ping-pong)");

    bind.Dispose();
    b.Current = 9f;
    Require(a.Current == 7f, "disposed bind stops propagating");
}

// ---- 4) cascade guard: an endless cycle fails LOUD, not by hanging ---------------
{
    var a = new Value<int>(0);
    var b = new Value<int>(0);
    var sa = a.Changed(v => b.Current = v + 1);   // always-different: a true cycle
    var sb = b.Changed(v => a.Current = v + 1);
    var threw = false;
    try
    {
        a.Current = 1;
    }
    catch (InvalidOperationException)
    {
        threw = true;
    }

    Require(threw, "listener cycle throws InvalidOperationException (loud, not a spin)");

    sa.Dispose();
    sb.Dispose();                          // end the cycle before probing recovery
    var recovered = 0;
    using var c = a.Changed(_ => recovered++);
    a.Current = 99;
    Require(recovered == 1, "after the guard fires, values work normally again");
}

// ---- 5) equality contract: reference types by reference, comparer override -------
{
    var payload = new object();
    var v = new Value<object?>(null);
    var fired = 0;
    using var sub = v.Changed(_ => fired++);

    v.Current = payload;
    v.Current = payload;                    // same instance — silent
    v.Current = new object();               // different instance — fires even if "equal-looking"
    Require(fired == 2, "reference types compare by reference (2 events, not 1)");

    var s = new Value<string>("a", StringComparer.OrdinalIgnoreCase);
    var sf = 0;
    using var ss = s.Changed(_ => sf++);
    s.Current = "A";                        // equal under the comparer — silent
    Require(sf == 0, "custom comparer honored (OrdinalIgnoreCase: 'A' == 'a')");
}

// ---- 6) BindTo self is refused -------------------------------------------------
{
    var v = new Value<int>(1);
    var threw = false;
    try
    {
        v.BindTo(v);
    }
    catch (ArgumentException)
    {
        threw = true;
    }

    Require(threw, "binding a value to itself throws ArgumentException");
}

// ---- 7) widget bindings: the "UI updates itself" law ----------------------------
{
    var label = new UiLabel("", float2.Zero);
    var text = new Value<string>("hello");
    using var lsub = label.BindText(text);
    Require(label.Text == "hello", "BindText pulls the initial text");
    text.Current = "bye";
    Require(label.Text == "bye", "BindText updates the label with no refresh code");
    lsub.Dispose();
    text.Current = "gone";
    Require(label.Text == "bye", "disposed BindText stops updating");
}

{
    var slider = new UiSlider(float2.Zero, new float2(100f, 20f), 0f, 10f, 1f, 3f);
    var model = new Value<float>(7f);
    using var ssub = slider.BindValue(model);
    Require(slider.Value == 7f, "BindValue: the bound value wins at bind (slider adopts 7)");

    var pushes = 0;
    using var watch = model.Changed(_ => pushes++);
    model.Current = 9f;
    Require(slider.Value == 9f, "value change moves the slider");
    slider.Value = 4f;
    Require(model.Current == 4f, "slider edit writes to the value");
    var before = pushes;
    slider.Value = 4f;                      // equal write — must be silent
    Require(pushes == before, "equal slider write is silent (counter unchanged)");

    ssub.Dispose();
    slider.Value = 1f;
    Require(model.Current == 4f, "disposed BindValue stops writes");
}

// ---- 8) listener-scale sanity (REPORT only — never a perf assert) ---------------
{
    var v = new Value<int>(0);
    var subs = new List<IDisposable>(10_000);
    for (var i = 0; i < 10_000; i++)
        subs.Add(v.Changed(_ => { }));

    var sw = Stopwatch.StartNew();
    v.Current = 1;
    sw.Stop();
    Console.WriteLine($"  note: 10,000 listeners notified in {sw.Elapsed.TotalMilliseconds:0.00} ms (report only)");

    foreach (var s in subs)
        s.Dispose();
    v.Current = 2;
    Require(true, "10,000 listener disposals complete without error");
}

if (failures > 0)
{
    Console.WriteLine($"ValueSmoke FAIL ({failures} of {checks} checks)");
    Environment.Exit(1);
}

Console.WriteLine($"ValueSmoke OK ({checks} checks)");
