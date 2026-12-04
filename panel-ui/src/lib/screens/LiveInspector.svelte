<script lang="ts">
  import Card from '../ui/Card.svelte';
  import Tile from '../ui/Tile.svelte';
  import Spark from '../ui/Spark.svelte';
  import Pill from '../ui/Pill.svelte';
  import Hierarchy from '../panels/Hierarchy.svelte';
  import InspectorPane from '../panels/InspectorPane.svelte';
  import PlayControls from '../panels/PlayControls.svelte';
  import { api, ui } from '../state.svelte';
  import type { LogEntry, StatsSnapshot, Verb, WorldData } from '../api/types';

  const HIST = 120;
  let stats = $state<StatsSnapshot | null>(null);
  let fpsHist = $state<number[]>([]);
  let msHist = $state<number[]>([]);
  let logs = $state<LogEntry[]>([]);
  let outLines = $state<string[]>([]);
  let verbs = $state<Verb[]>([]);
  let cmd = $state('');
  let paused = $state(false);
  let levels = $state<Record<LogEntry['level'], boolean>>({ debug: true, info: true, warn: true, error: true });
  let gains = $state({ master: 0.8, music: 1, sfx: 1, ui: 1 });
  let world = $state<WorldData | null>(null);

  // Resizable side panes — widths persisted in localStorage.
  function loadW(key: string, def: number): number {
    const v = Number(localStorage.getItem(`amoyfeels.panel.live.${key}`));
    return Number.isFinite(v) && v >= 160 && v <= 480 ? v : def;
  }
  let leftW = $state(loadW('left', 220));
  let rightW = $state(loadW('right', 260));

  function startDrag(side: 'left' | 'right') {
    return (ev: MouseEvent) => {
      ev.preventDefault();
      const startX = ev.clientX;
      const startW = side === 'left' ? leftW : rightW;
      const move = (e: MouseEvent): void => {
        const d = side === 'left' ? e.clientX - startX : startX - e.clientX;
        const w = Math.min(480, Math.max(160, startW + d));
        if (side === 'left') leftW = w;
        else rightW = w;
      };
      const up = (): void => {
        window.removeEventListener('mousemove', move);
        window.removeEventListener('mouseup', up);
        localStorage.setItem(`amoyfeels.panel.live.${side}`, String(side === 'left' ? leftW : rightW));
      };
      window.addEventListener('mousemove', move);
      window.addEventListener('mouseup', up);
    };
  }

  function keyResize(side: 'left' | 'right') {
    return (ev: KeyboardEvent) => {
      const step = ev.shiftKey ? 32 : 8;
      const raw = ev.key === 'ArrowLeft' ? -step : ev.key === 'ArrowRight' ? step : 0;
      if (!raw) return;
      ev.preventDefault();
      const d = side === 'left' ? raw : -raw;
      const w = Math.min(480, Math.max(160, (side === 'left' ? leftW : rightW) + d));
      if (side === 'left') leftW = w;
      else rightW = w;
      localStorage.setItem(`amoyfeels.panel.live.${side}`, String(w));
    };
  }

  const selected = $derived(world?.entities.find(e => e.id === ui.selectedEntity) ?? null);

  $effect(() => {
    const g = ui.attached;
    if (!g) return;
    api.commands(g.port, g.token).then(v => (verbs = v)).catch(() => (verbs = []));
    const stopStats = api.streamStats(g.port, g.token, s => {
      stats = s;
      fpsHist = [...fpsHist.slice(-(HIST - 1)), s.fps];
      msHist = [...msHist.slice(-(HIST - 1)), s.frameMs];
    });
    const stopLogs = api.streamLogs(g.port, g.token, 0, entries => {
      if (!paused) logs = [...logs, ...entries].slice(-200);
    });
    return () => {
      stopStats();
      stopLogs();
    };
  });

  // World introspection (Hierarchy/Inspector) — polled ~500ms by the api layer.
  $effect(() => {
    const g = ui.attached;
    if (!g) return;
    const stop = api.streamWorld(g.port, g.token, w => {
      world = w;
    });
    return () => stop();
  });

  async function send(c: string): Promise<void> {
    const g = ui.attached;
    if (!g || !c.trim()) return;
    outLines = [...outLines, `> ${c}`];
    cmd = '';
    try {
      const r = await api.console(g.port, g.token, c);
      outLines = [...outLines, ...(r.ok ? r.output.split('\n') : [`! ${r.output}`])];
    } catch (e) {
      outLines = [...outLines, `! ${String(e)}`];
    }
  }

  function onVolume(bus: keyof typeof gains): void {
    void send(`volume ${bus} ${gains[bus].toFixed(2)}`);
  }

  function onKey(e: KeyboardEvent): void {
    if (e.key === 'Enter') void send(cmd);
    else if (e.key === 'ArrowUp' && outLines.length) {
      const last = [...outLines].reverse().find(l => l.startsWith('> '));
      if (last) cmd = last.slice(2);
    }
  }

  const shown = $derived(logs.filter(l => levels[l.level]));
</script>

{#if !ui.attached}
  <Card title="No game attached" desc="Attach a dev build from the Dashboard — one click.">
    <button class="primary" onclick={() => (ui.screen = 'dashboard')}>Go to Dashboard</button>
  </Card>
{:else}
  <div class="livehead">
    <span class="lhtitle">Live Inspector</span>
    <PlayControls frame={stats ? stats.game.frame : 0} />
  </div>
  <div class="split" style="grid-template-columns: {leftW}px 6px minmax(320px, 1fr) 6px {rightW}px">
    <aside class="pane">
      <div class="panehead">Hierarchy</div>
      <Hierarchy {world} />
    </aside>
    <div class="handle" role="slider" aria-orientation="horizontal" tabindex="0"
      aria-label="Resize hierarchy pane" aria-valuemin={160} aria-valuemax={480} aria-valuenow={leftW}
      onmousedown={startDrag('left')} onkeydown={keyResize('left')}></div>
    <main class="mid">
    <div class="grid">
    <div class="tiles">
      <Tile label="FPS" value={stats ? stats.fps.toFixed(1) : '—'} tone="accent" />
      <Tile label="Frame" value={stats ? stats.frameMs.toFixed(1) : '—'} unit="ms" tone="accent" />
      <Tile label="Memory" value={stats ? (stats.memory.managedBytes / 1e6).toFixed(0) : '—'} unit="MB" />
      <Tile label="Frame # " value={stats ? String(stats.game.frame) : '—'} />
    </div>

    <Card title="History" desc="FPS and frame time — live over SSE.">
      <div class="sparks">
        <div><span class="cap">fps</span><Spark values={fpsHist} color="#38d0c4" /></div>
        <div><span class="cap">frame ms</span><Spark values={msHist} color="#7c9cff" /></div>
      </div>
    </Card>

    <Card title="Renderer & world" desc="From RendererStats + ECS/physics counters.">
      {#if stats}
        <div class="tiles small">
          <Tile label="Draw calls" value={String(stats.renderer.drawCalls)} />
          <Tile label="Batches" value={String(stats.renderer.batches)} />
          <Tile label="Sprites" value={String(stats.renderer.sprites)} />
          <Tile label="Tex binds" value={String(stats.renderer.textureBinds)} />
          <Tile label="Entities" value={String(stats.world.entities)} />
          <Tile label="Bodies" value={String(stats.world.bodies)} />
          <Tile label="Particles" value={String(stats.world.particles)} />
          <Tile label="Vertices" value={String(stats.renderer.vertices)} />
        </div>
      {:else}
        <p class="dim">waiting for first snapshot…</p>
      {/if}
    </Card>

    <Card title="Mixer" desc="Each change runs the `volume` verb — the same verb the console and agents use.">
      {#each Object.keys(gains) as bus (bus)}
        <label class="mix">
          <span>{bus}</span>
          <input
            type="range" min="0" max="1" step="0.05"
            bind:value={gains[bus as keyof typeof gains]}
            onchange={() => onVolume(bus as keyof typeof gains)}
          />
          <span class="mono">{gains[bus as keyof typeof gains].toFixed(2)}</span>
        </label>
      {/each}
      <div class="quick">
        <button onclick={() => send('music calm')}>music calm</button>
        <button onclick={() => send('music upbeat')}>music upbeat</button>
        <button onclick={() => send('music off')}>music off</button>
        <button onclick={() => send('fx palette 2')}>fx palette</button>
        <button onclick={() => send('fx flash')}>fx flash</button>
        <button onclick={() => send('transition wipeleft')}>transition</button>
        <button onclick={() => send('stress 5000')}>stress 5k</button>
        <button onclick={() => send('stress 50000')}>stress 50k</button>
      </div>
    </Card>

    <Card title="Console remote" desc="Commands route through the game's verb registry.">
      <div class="term">
        {#each outLines as line, i (i)}<div class="line" class:err={line.startsWith('!')}>{line}</div>{/each}
      </div>
      <div class="cmdrow">
        <input
          placeholder={verbs.length ? `try: ${verbs[0]?.usage ?? ''}` : 'help'}
          bind:value={cmd}
          onkeydown={onKey}
        />
        <button class="primary" onclick={() => send(cmd)}>Run</button>
      </div>
    </Card>

    <Card title="Log stream">
      <div class="chiprow">
        {#each Object.keys(levels) as lvl (lvl)}
          <button class="chip" class:off={!levels[lvl as LogEntry['level']]}
            onclick={() => (levels[lvl as LogEntry['level']] = !levels[lvl as LogEntry['level']])}>
            {lvl}
          </button>
        {/each}
        <Pill tone={paused ? 'warn' : 'ok'}>{paused ? 'paused' : 'streaming'}</Pill>
        <button onclick={() => (paused = !paused)}>{paused ? 'Resume' : 'Pause'}</button>
        <button onclick={() => (logs = [])}>Clear</button>
      </div>
      <div class="term logs">
        {#each shown as l (l.seq)}
          <div class="line"><span class="t">{l.t}</span> <span class="lvl {l.level}">{l.level}</span> {l.msg}</div>
        {/each}
      </div>
    </Card>
    </div>
    </main>
    <div class="handle" role="slider" aria-orientation="horizontal" tabindex="0"
      aria-label="Resize inspector pane" aria-valuemin={160} aria-valuemax={480} aria-valuenow={rightW}
      onmousedown={startDrag('right')} onkeydown={keyResize('right')}></div>
    <aside class="pane">
      <div class="panehead">Inspector</div>
      <InspectorPane entity={selected} />
    </aside>
  </div>
{/if}

<style>
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 16px; }
  .tiles {
    grid-column: 1 / -1; display: grid;
    grid-template-columns: repeat(auto-fit, minmax(130px, 1fr)); gap: 10px;
  }
  .sparks { display: flex; gap: 24px; }
  .cap { color: var(--dim); font-size: 10.5px; text-transform: uppercase; letter-spacing: .6px; }
  .mix { display: flex; align-items: center; gap: 10px; padding: 3px 0; }
  .mix span:first-child { width: 56px; color: var(--dim); text-transform: capitalize; }
  .mix input { flex: 1; }
  .quick { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 10px; }
  .term {
    background: var(--bg); border: 1px solid var(--line); border-radius: var(--radius-sm);
    padding: 8px 10px; min-height: 80px; max-height: 180px; overflow: auto;
    font-family: var(--mono); font-size: 11px;
  }
  .term.logs { max-height: 220px; }
  .line { padding: 1px 0; color: var(--txt); }
  .line.err { color: var(--bad); }
  .t { color: var(--dim); }
  .lvl { font-size: 10px; text-transform: uppercase; }
  .lvl.warn { color: var(--warn); }
  .lvl.error { color: var(--bad); }
  .lvl.info { color: var(--acc); }
  .lvl.debug { color: var(--dim); }
  .cmdrow { display: flex; gap: 8px; margin-top: 8px; }
  .cmdrow input { flex: 1; font-family: var(--mono); }
  .chiprow { display: flex; gap: 6px; align-items: center; margin-bottom: 8px; flex-wrap: wrap; }
  .chip { padding: 2px 10px; font-size: 11px; border-radius: 20px; }
  .chip.off { opacity: .4; }
  .dim { color: var(--dim); }

  /* ---- 3-pane editor layout (Hierarchy | live content | Inspector) ---- */
  .livehead {
    display: flex; align-items: center; justify-content: space-between;
    margin-bottom: 10px;
  }
  .lhtitle { font-weight: 700; font-size: 14px; }
  .split {
    display: grid; grid-template-columns: 220px 6px minmax(320px, 1fr) 6px 260px;
    gap: 0; min-height: 0; height: calc(100vh - 150px);
  }
  .pane {
    background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius-sm);
    display: flex; flex-direction: column; min-height: 0; overflow: hidden;
  }
  .panehead {
    padding: 6px 10px; border-bottom: 1px solid var(--line);
    font-size: 10.5px; text-transform: uppercase; letter-spacing: .6px; color: var(--acc);
  }
  .handle {
    cursor: col-resize; background: transparent; position: relative;
  }
  .handle:hover { background: color-mix(in srgb, var(--acc) 25%, transparent); }
  .mid { min-width: 0; overflow: auto; padding-right: 2px; }
  .mid .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 16px; }
  @media (max-width: 1100px) {
    .split { grid-template-columns: 1fr !important; height: auto; }
    .handle { display: none; }
    .pane { max-height: 260px; margin-bottom: 10px; }
  }
</style>
