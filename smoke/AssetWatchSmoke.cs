// AssetWatchSmoke — the AssetWatcher + ReloadRegistry contract, headless:
// change detection, burst debounce, extension filtering, registry dispatch,
// failure isolation, disposal, and steady-state allocation behaviour.
// Revision 1: initial (runfile cache-bust marker AW1).
#:project ../src/AmoyFeels.Assets/AmoyFeels.Assets.csproj

using AmoyFeels.Assets;

static class AssetWatchSmoke
{
    static int failed;

    static void Check(bool ok, string name)
    {
        if (!ok) failed++;
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {name}");
    }

    static void Pump(AssetWatcher watcher, int budgetMs, Func<bool>? stopEarly = null, int stepMs = 10)
    {
        var end = Environment.TickCount64 + budgetMs;
        while (Environment.TickCount64 < end)
        {
            watcher.Update();
            if (stopEarly?.Invoke() == true) return;
            Thread.Sleep(stepMs);
        }
    }

    static void Main()
    {
        var dir = Path.Combine(Path.GetTempPath(), "amoywatch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var opts = () => new WatchOptions { PollSeconds = 0.05, DebounceSeconds = 0.1 };

        try
        {
            // ---- 1+2: change detection and re-detection -----------------------
            using (var w = new AssetWatcher(dir, opts()))
            {
                var seen = new List<string>();
                w.Changed += p => seen.Add(p);
                var a = Path.Combine(dir, "a.png");
                File.WriteAllBytes(a, [1, 2, 3]);
                Pump(w, 1500, () => seen.Count >= 1);
                Check(seen.Count >= 1 && seen[0] == a,
                    $"detect: write fires Changed with the right path (in time: {seen.Count >= 1})");
                File.AppendAllBytes(a, [4, 5, 6, 7]);
                Pump(w, 1500, () => seen.Count >= 2);
                Check(seen.Count >= 2, "detect: second edit fires again");

                // ---- 3: burst debounce --------------------------------------
                var burst = Path.Combine(dir, "burst.csv");
                for (var i = 0; i < 10; i++)
                {
                    File.WriteAllBytes(burst, new byte[] { (byte)i, 9, 9 });
                    Thread.Sleep(5);
                }
                Pump(w, 1200, () => seen.Count(p => p == burst) >= 1);
                var burstEvents = seen.Count(p => p == burst);
                Check(burstEvents is >= 1 and <= 2,
                    $"debounce: 10 rapid writes coalesce (events={burstEvents})");

                // ---- 4: extension filter ------------------------------------
                File.WriteAllText(Path.Combine(dir, "notes.txt"), "not an asset");
                Pump(w, 700);
                Check(seen.All(p => !p.EndsWith(".txt", StringComparison.Ordinal)),
                    "filter: .txt changes do not fire");

                // ---- 7: disposal stops events -------------------------------
                w.Dispose();
                File.AppendAllBytes(a, [8, 8, 8, 8]);
                for (var i = 0; i < 30; i++) { w.Update(); Thread.Sleep(10); }
                Check(seen.Count == 3 || seen.Count == 4, // 2 for a.png + 1..2 burst
                    $"dispose: no events after Dispose (count={seen.Count})");
            }

            // ---- 5+6: reload registry --------------------------------------
            var reg = new ReloadRegistry();
            var key = Path.Combine(dir, "a.png");
            var hits = 0;
            Exception? failedWith = null;
            reg.ReloadFailed += (_, e) => failedWith = e;
            reg.Register(key, () => hits++);
            Check(reg.Reload(key) && hits == 1 && reg.Count == 1,
                "registry: registered handler runs with the right path");
            Check(!reg.Reload(Path.Combine(dir, "nope.png")), "registry: unknown path -> false, no crash");
            reg.Register(key, () => throw new InvalidOperationException("bad asset"));
            Check(!reg.Reload(key) && failedWith is InvalidOperationException,
                "registry: throwing handler isolated via ReloadFailed");
            reg.Unregister(key);
            Check(!reg.Reload(key) && reg.Count == 0, "registry: unregistered -> no invoke");

            // ---- 8: steady-state allocation --------------------------------
            var dir2 = Path.Combine(dir, "alloc");
            Directory.CreateDirectory(dir2);
            for (var i = 0; i < 8; i++)
                File.WriteAllBytes(Path.Combine(dir2, $"f{i}.csv"), [(byte)i]);
            using (var w = new AssetWatcher(dir2, new WatchOptions { PollSeconds = 0, DebounceSeconds = 0 }))
            {
                for (var i = 0; i < 100; i++) w.Update();     // warmup
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 1000; i++) w.Update();
                var delta = GC.GetAllocatedBytesForCurrentThread() - before;
                Console.WriteLine($"  evidence: 1000 Update() polls allocated {delta} bytes (8 files)");
                Check(delta < 1024, $"zero-alloc: steady-state polling ({delta} bytes < 1024)");
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }

        Console.WriteLine(failed == 0 ? "AssetWatchSmoke OK" : $"AssetWatchSmoke FAILED ({failed} checks)");
        Environment.Exit(failed == 0 ? 0 : 1);
    }
}
