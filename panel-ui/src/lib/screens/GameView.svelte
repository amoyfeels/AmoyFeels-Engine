<script lang="ts">
  // GameView — read-only live framebuffer from the attached game inside the dockable workspace.
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api, togglePlayProject, ui } from '../state.svelte';

  let frameUrl = $state('');
  let error = $state('');
  let loading = $state(false);
  let lastUpdated = $state('');
  let objectUrl: string | null = null;

  function clearFrame(): void {
    if (objectUrl) {
      URL.revokeObjectURL(objectUrl);
      objectUrl = null;
    }
    frameUrl = '';
    lastUpdated = '';
  }

  async function refresh(): Promise<void> {
    if (loading) return;
    const game = ui.attached;
    if (!game && !ui.simulated) {
      clearFrame();
      error = '';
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
    }
  }

  onMount(() => {
    void refresh();
    const id = setInterval(() => void refresh(), 1000);
    return () => {
      clearInterval(id);
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  });
</script>

<div class="wrap">
  {#if !ui.attached && !ui.simulated}
    <Card title="Game View" desc="Read-only live framebuffer captured over GameLink.">
      <p class="dim">No live dev build attached yet. Launch your project to mirror its framebuffer here.</p>
      {#if ui.activeProjectPath}
        <button class="primary mt" onclick={() => void togglePlayProject()}>▶ Play Active Project</button>
      {/if}
    </Card>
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
        {#if lastUpdated}<span class="dim">Updated {lastUpdated}</span>{/if}
        <button class="mini" onclick={() => void refresh()} disabled={loading}>↻</button>
      </div>
    </div>

    {#if error}
      <div class="error">
        <b>Frame unavailable:</b>
        <span>{error}</span>
        <button onclick={() => void refresh()}>Retry</button>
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
  .mini { padding: 2px 7px; font-size: 11px; }
  .stage {
    flex: 1; min-height: 0; display: grid; place-items: center;
    background: #05080f; border: 1px solid var(--line); border-radius: var(--radius-sm);
    overflow: hidden; padding: 8px;
  }
  .frame { max-width: 100%; max-height: 100%; object-fit: contain; image-rendering: pixelated; }
  .dim { color: var(--dim); font-size: 11.5px; }
  .mt { margin-top: 10px; }
  .error {
    display: flex; align-items: center; gap: 8px; padding: 7px 10px;
    border: 1px solid var(--bad); border-radius: var(--radius-sm); color: var(--bad); font-size: 11.5px;
  }
  .error span { flex: 1; }
</style>
