<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api, ui } from '../state.svelte';
  import type { GameLinkInfo } from '../api/types';

  let games = $state<GameLinkInfo[]>([]);
  let error = $state('');

  onMount(() => {
    api.games().then(g => (games = g)).catch(e => (error = String(e)));
  });

  function attach(g: GameLinkInfo): void {
    ui.attached = g;
    ui.screen = 'live';
  }
</script>

<div class="grid">
  <Card title="Detected games" desc="Dev builds announce themselves over GameLink — attach in one click.">
    {#if error}<p class="err">{error}</p>{/if}
    {#if games.length === 0 && !error}
      <p class="empty">No dev builds running. Start your game with <code>dotnet run</code> — it appears here.</p>
    {/if}
    {#each games as g (g.port)}
      <div class="row">
        <div>
          <b>{g.name}</b> <Pill tone="acc">pid {g.pid}</Pill> <Pill>port {g.port}</Pill>
          <div class="when">started {new Date(g.startedAt).toLocaleTimeString()}</div>
        </div>
        <button class="primary" onclick={() => attach(g)}>Attach</button>
      </div>
    {/each}
  </Card>

  <Card title="SDK & feed" desc="Installed engine packages and the local NuGet source.">
    <div class="row"><span>SDK versions</span><b>1.2.0 · 1.1.0 (side-by-side)</b></div>
    <div class="row"><span>Feed</span><b>amoyfeels-local · 22 packages · registered ✓</b></div>
    <div class="row"><span>Public packages</span><b>AmoyFeels.Core … AmoyFeels.GameLink</b></div>
  </Card>

  <Card title="Quick links" desc="Docs and getting started.">
    <div class="links">
      <a href="https://engine.amoyfeels.com/articles/GETTING-STARTED" target="_blank" rel="noreferrer">Getting Started →</a>
      <a href="https://engine.amoyfeels.com/api" target="_blank" rel="noreferrer">API reference →</a>
      <a href="https://engine.amoyfeels.com/API.md" target="_blank" rel="noreferrer">Entire API (markdown) →</a>
    </div>
  </Card>
</div>

<style>
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: 16px; }
  .row {
    display: flex; justify-content: space-between; align-items: center; gap: 10px;
    padding: 8px 0; border-bottom: 1px dashed var(--line);
  }
  .row:last-child { border-bottom: none; }
  .when { color: var(--dim); font-size: 11px; }
  .empty, .err { color: var(--dim); font-size: 12px; }
  .err { color: var(--bad); }
  .links { display: flex; flex-direction: column; gap: 6px; }
  a { color: var(--acc2); text-decoration: none; }
  a:hover { text-decoration: underline; }
</style>
