<script lang="ts">
  // GameView — live read-only framebuffer mirror from the attached game inside the dockable workspace.
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api, togglePlayProject, ui } from '../state.svelte';

  let frameUrl = $state('');
  let error = $state('');
  let loading = $state(false);
  let lastUpdated = $state('');
  let intervalMs = $state(250); // 4 Hz smooth default; 100ms (10 Hz), 1000ms (1 Hz), 0 = paused
  let objectUrl: string | null = null;
  let timer: ReturnType<typeof setTimeout> | null = null;
  let alive = true;

  const activeProject = $derived(ui.projects.find(p => p.path === ui.activeProjectPath) ?? null);
  const activeRun = $derived(
    ui.activeProjectPath ? (ui.runningGames.find(r => r.path === ui.activeProjectPath && r.alive) ?? null) : null
  );

  function clearFrame(): void {
    if (objectUrl) {
      URL.revokeObjectURL(objectUrl);
      objectUrl = null;
    }
    frameUrl = '';
    lastUpdated = '';
  }

  function scheduleNext(): void {
    if (timer) { clearTimeout(timer); timer = null; }
    if (!alive || intervalMs <= 0) return;
    timer = setTimeout(() => void refresh(true), intervalMs);
  }

  async function refresh(reschedule = false): Promise<void> {
    if (loading) {
      if (reschedule) scheduleNext();
      return;
    }
    const game = ui.attached;
    if (!game && !ui.simulated) {
      clearFrame();
      error = '';
      if (reschedule) scheduleNext();
      return;
    }

    loading = true;
    try {
      const blob = game ? await api.frame(game.port, game.token) : await api.frame(0, '');
      const next = URL.createObjectURL(blob);
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      objectUrl = next;
      frameUrl = next;
      error = '';
      lastUpdated = new Date().toLocaleTimeString();
    } catch (e) {
      error = e instanceof Error ? e.message : String(e);
    } finally {
      loading = false;
      if (reschedule) scheduleNext();
    }
  }

  function saveSnapshot(): void {
    if (!frameUrl) return;
    const a = document.createElement('a');
    a.href = frameUrl;
    const name = (ui.attached?.name ?? activeProject?.name ?? 'amoyfeels').replace(/[^a-zA-Z0-9_-]+/g, '-');
    a.download = `${name}-${Date.now()}.png`;
    a.click();
  }

  function onRateChange(ev: Event): void {
    intervalMs = Number((ev.currentTarget as HTMLSelectElement).value);
    if (intervalMs > 0) void refresh(true);
    else if (timer) { clearTimeout(timer); timer = null; }
  }

  onMount(() => {
    alive = true;
    void refresh(true);
    return () => {
      alive = false;
      if (timer) clearTimeout(timer);
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  });
</script>

<div class="wrap">
  {#if !ui.attached && !ui.simulated}
    {#if activeRun}
      <Card
        title={`${activeProject?.name ?? 'Game'} is running (pid ${activeRun.pid})`}
        desc="Waiting for a live GameLink connection from the running game window…"
      >
        <p class="dim">
          Your game is playing in its native Vulkan window. If GameLink does not attach automatically within a few seconds,
          upgrade this project's pinned SDK version in the <b>Projects</b> tab to a build with automatic <code>AmoyFeels.Hosting</code> GameLink support.
        </p>
        <div class="actrow">
          <button class="danger" onclick={() => void togglePlayProject()}>■ Stop Game</button>
        </div>
      </Card>
    {:else}
      <Card title="Game View" desc="Live read-only framebuffer mirror captured over GameLink while your game runs.">
        <p class="dim">Launch your active project to mirror its framebuffer here alongside live stats and Pause / Step controls.</p>
        {#if ui.activeProjectPath}
          <div class="actrow">
            <button class="primary" onclick={() => void togglePlayProject()}>▶ Play Active Project</button>
          </div>
        {/if}
      </Card>
    {/if}
  {:else}
    <div class="hud">
      <div class="left">
        {#if ui.simulated}
          <Pill tone="warn">Simulated</Pill>
        {:else if ui.attached}
          <Pill tone="ok">● {ui.attached.name} :{ui.attached.port}</Pill>
        {/if}
        {#if ui.stats}
          <span class="mono dim">{ui.stats.fps.toFixed(1)} FPS · {ui.stats.frameMs.toFixed(1)} ms</span>
        {/if}
      </div>
      <div class="right">
        <select class="rate" aria-label="Mirror refresh rate" value={intervalMs} onchange={onRateChange}>
          <option value={100}>10 Hz</option>
          <option value={250}>4 Hz</option>
          <option value={1000}>1 Hz</option>
          <option value={0}>Paused</option>
        </select>
        {#if lastUpdated}<span class="dim">{lastUpdated}</span>{/if}
        <button class="mini" onclick={saveSnapshot} disabled={!frameUrl} title="Save PNG snapshot">Snapshot</button>
        <button class="mini" onclick={() => void refresh(false)} disabled={loading} title="Refresh frame now">↻</button>
      </div>
    </div>

    {#if error}
      <div class="error">
        <b>Frame unavailable:</b>
        <span>{error}</span>
        <button onclick={() => void refresh(false)}>Retry</button>
      </div>
    {/if}

    <div class="stage">
      {#if frameUrl}
        <img class="frame" src={frameUrl} alt="Read-only game framebuffer" />
      {:else if !error}
        <p class="dim">Waiting for the first frame…</p>
      {/if}
    </div>
  {/if}
</div>

<style>
  .wrap { display: flex; flex-direction: column; height: 100%; min-height: 0; padding: 12px; gap: 10px; }
  .hud {
    display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap;
    padding: 6px 10px; background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius-sm);
  }
  .left, .right { display: flex; align-items: center; gap: 8px; }
  .rate { padding: 2px 6px; font-size: 11px; }
  .mini { padding: 2px 8px; font-size: 11px; }
  .stage {
    flex: 1; min-height: 0; display: grid; place-items: center;
    background: #05080f; border: 1px solid var(--line); border-radius: var(--radius-sm);
    overflow: hidden; padding: 8px;
  }
  .frame { max-width: 100%; max-height: 100%; object-fit: contain; image-rendering: pixelated; }
  .dim { color: var(--dim); font-size: 11.5px; }
  .actrow { display: flex; gap: 8px; margin-top: 10px; }
  .error {
    display: flex; align-items: center; gap: 8px; padding: 7px 10px;
    border: 1px solid var(--bad); border-radius: var(--radius-sm); color: var(--bad); font-size: 11.5px;
  }
  .error span { flex: 1; }
</style>
