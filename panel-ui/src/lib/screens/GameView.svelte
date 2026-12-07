<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import { api, ui } from '../state.svelte';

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

{#if !ui.attached && !ui.simulated}
  <Card title="No game attached" desc="Attach a dev build from the Dashboard to see its framebuffer.">
    <button class="primary" onclick={() => (ui.screen = 'dashboard')}>Go to Dashboard</button>
  </Card>
{:else}
  <div class="head">
    <div>
      <h1>Game View</h1>
      <p class="sub">Read-only framebuffer · refreshes every second</p>
    </div>
    <div class="status">
      {#if ui.simulated}
        <span class="pill sim">Simulated</span>
      {:else if ui.attached}
        <span class="pill live">● {ui.attached.name} :{ui.attached.port}</span>
      {/if}
      {#if loading}<span class="dim">refreshing…</span>{/if}
    </div>
  </div>

  {#if error}
    <div class="error">
      <b>Frame unavailable</b>
      <span>{error}</span>
      <button onclick={() => void refresh()}>Retry</button>
    </div>
  {/if}

  <Card
    title={ui.simulated ? 'Simulated frame' : (ui.attached?.name ?? 'Game frame')}
    desc="The image is captured on the game's render thread. This view never sends input."
  >
    {#if frameUrl}
      <img class="frame" src={frameUrl} alt="Read-only game framebuffer" />
    {:else if !error}
      <p class="dim">Waiting for the first frame…</p>
    {/if}
    <div class="foot">
      {#if lastUpdated}<span>Updated {lastUpdated}</span>{/if}
      <span class="dim">PNG over GameLink</span>
    </div>
  </Card>
{/if}

<style>
  .head {
    display: flex;
    align-items: flex-start;
    justify-content: space-between;
    gap: 16px;
    margin-bottom: 14px;
  }
  h1 { margin: 0 0 4px; font-size: 20px; }
  .sub { margin: 0; color: var(--dim); font-size: 12px; }
  .status { display: flex; align-items: center; gap: 10px; }
  .pill {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 20px;
    padding: 2px 12px; font-size: 11.5px; color: var(--dim);
  }
  .pill.live { color: var(--ok); border-color: var(--ok); }
  .pill.sim { color: var(--warn); border-color: var(--warn); }
  .frame {
    display: block;
    width: 100%;
    height: auto;
    border: 1px solid var(--line);
    border-radius: var(--radius-sm);
    background: #05080f;
  }
  .foot {
    display: flex;
    justify-content: space-between;
    gap: 12px;
    margin-top: 10px;
    color: var(--dim);
    font-size: 11px;
  }
  .dim { color: var(--dim); font-size: 12px; }
  .error {
    display: flex;
    align-items: center;
    gap: 10px;
    margin-bottom: 12px;
    padding: 8px 12px;
    border: 1px solid var(--bad);
    border-radius: var(--radius-sm);
    color: var(--bad);
    font-size: 12px;
  }
  .error span { flex: 1; }
  .error button {
    background: none; border: 1px solid var(--bad); border-radius: 8px;
    color: var(--bad); padding: 3px 10px; cursor: pointer;
  }
  .primary {
    background: var(--acc); border: none; border-radius: 8px;
    color: var(--bg); padding: 6px 12px; font-weight: 600; cursor: pointer;
  }
</style>
