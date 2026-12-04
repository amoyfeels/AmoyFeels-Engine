<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import BrowseModal from '../ui/BrowseModal.svelte';
  import { api, ui, refreshProjects } from '../state.svelte';
  import type { GameLinkInfo } from '../api/types';

  let games = $state<GameLinkInfo[]>([]);
  let error = $state('');
  let newPath = $state('');
  let projError = $state('');
  let browseOpen = $state(false);

  onMount(() => {
    api.games().then(g => (games = g)).catch(e => (error = String(e)));
    refreshProjects().catch(e => (projError = String(e)));
  });

  function attach(g: GameLinkInfo): void {
    ui.attached = g;
    ui.screen = 'live';
  }

  function switchProject(path: string): void {
    projError = '';
    api.setActiveProject(path).then(refreshProjects).catch(e => (projError = String(e)));
  }

  function addProject(): void {
    projError = '';
    api
      .addProject(newPath.trim())
      .then(() => {
        newPath = '';
        return refreshProjects();
      })
      .catch(e => (projError = String(e)));
  }
</script>

<div class="grid">
  <Card title="Projects" desc="Click a project to make it active — persisted across restarts.">
    {#each ui.projects as p (p.path)}
      <button class="prow" class:on={p.path === ui.activeProjectPath} onclick={() => switchProject(p.path)}>
        <div>
          <b>{p.name}</b> <Pill tone="acc">{p.engineVersion}</Pill>
          <div class="when">{p.path}{p.lastOpened ? ` · opened ${new Date(p.lastOpened).toLocaleString()}` : ''}</div>
        </div>
        {#if p.path === ui.activeProjectPath}<Pill tone="acc">active</Pill>{/if}
      </button>
    {/each}
    {#if ui.projects.length === 0}
      <p class="empty">No projects registered yet.</p>
    {/if}
    <div class="addrow">
      <input placeholder="/path/to/game folder" bind:value={newPath} />
      <button class="primary" onclick={addProject}>Add project</button>
      <button onclick={() => (browseOpen = true)}>Browse…</button>
    </div>
    {#if projError}<p class="err">{projError}</p>{/if}
    <BrowseModal open={browseOpen} onPick={(p) => { newPath = p; browseOpen = false; }} onClose={() => (browseOpen = false)} />
  </Card>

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
  .prow {
    display: flex; justify-content: space-between; align-items: center; gap: 10px; width: 100%;
    background: none; border: 1px solid transparent; border-radius: 8px;
    padding: 8px 10px; color: var(--txt); font-size: 12px; text-align: left; cursor: pointer;
  }
  .prow:hover { border-color: var(--line); }
  .prow.on { border-color: var(--acc); }
  .addrow { display: flex; gap: 6px; margin-top: 10px; }
  .addrow input {
    flex: 1; background: var(--panel); border: 1px solid var(--line); border-radius: 8px;
    padding: 6px 9px; color: var(--txt); font-size: 12px;
  }
  .addrow .primary {
    background: var(--acc); border: none; border-radius: 8px; padding: 6px 12px;
    color: var(--bg); font-size: 12px; font-weight: 600; cursor: pointer;
  }
  a { color: var(--acc2); text-decoration: none; }
  a:hover { text-decoration: underline; }
</style>
