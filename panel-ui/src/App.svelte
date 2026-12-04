<script lang="ts">
  import { onMount } from 'svelte';
  import { initApi, readStoredToken } from './lib/api/index';
  import { ui, setApi, refreshProjects, api } from './lib/state.svelte';
  import Dashboard from './lib/screens/Dashboard.svelte';
  import LiveInspector from './lib/screens/LiveInspector.svelte';
  import ConsoleScreen from './lib/screens/ConsoleScreen.svelte';
  import BuildShip from './lib/screens/BuildShip.svelte';
  import SettingsDocs from './lib/screens/SettingsDocs.svelte';
  import BrowseModal from './lib/ui/BrowseModal.svelte';

  let ready = $state(false);
  let projOpen = $state(false);
  let newPath = $state('');
  let addError = $state('');
  let browseOpen = $state(false);
  let projEl: HTMLDivElement | undefined = $state();

  const activeName = $derived(
    ui.projects.find(p => p.path === ui.activeProjectPath)?.name ??
    (ui.projects.length > 0 ? 'None' : '—')
  );

  function switchProject(path: string): void {
    addError = '';
    api.setActiveProject(path).then(refreshProjects).catch(e => (addError = String(e)));
  }

  function addProject(): void {
    addError = '';
    api
      .addProject(newPath.trim())
      .then(() => {
        newPath = '';
        return refreshProjects();
      })
      .catch(e => (addError = String(e)));
  }

  onMount(() => {
    ui.panelToken = readStoredToken();
    initApi().then(sel => {
      setApi(sel.api);
      ui.simulated = sel.simulated;
      ready = true;
      refreshProjects().catch(() => {});
    });
  });

  const nav: Array<{ id: typeof ui.screen; label: string }> = [
    { id: 'dashboard', label: '▦ Dashboard' },
    { id: 'live', label: '◉ Live Inspector' },
    { id: 'console', label: '›_ Console' },
    { id: 'build', label: '⛭ Build & Ship' },
    { id: 'settings', label: '⚙ Settings & Docs' }
  ];
</script>

<div class="app">
  <header class="topbar">
    <span class="logo">◈ AmoyFeels Panel</span>
    <div class="projmenu" bind:this={projEl}>
      <button class="pill projbtn" onclick={() => (projOpen = !projOpen)}>Project: {activeName} ▾</button>
      {#if projOpen}
        <div class="projpop">
          {#each ui.projects as p (p.path)}
            <button class="projitem" class:on={p.path === ui.activeProjectPath} onclick={() => switchProject(p.path)}>
              <b>{p.name}</b> <span class="dim">{p.engineVersion}</span>
            </button>
          {/each}
          {#if ui.projects.length === 0}<p class="dim">No projects yet — add one below.</p>{/if}
          <div class="projadd">
            <input placeholder="/path/to/game folder" bind:value={newPath} />
            <button onclick={addProject}>Add</button>
            <button onclick={() => (browseOpen = true)}>Browse…</button>
          </div>
          {#if addError}<p class="err">{addError}</p>{/if}
        </div>
      {/if}
    </div>
    <BrowseModal open={browseOpen} onPick={(p) => { newPath = p; browseOpen = false; }} onClose={() => (browseOpen = false)} />
    <span class="pill">SDK feed: amoyfeels-local ✓</span>
    {#if ready && !ui.simulated && ui.attached}
      <span class="pill live">● Live — {ui.attached.name} :{ui.attached.port}</span>
      <button class="detach" onclick={() => (ui.attached = null)}>Detach</button>
    {:else if ready && ui.simulated}
      <span class="pill sim">● Simulated</span>
    {:else}
      <span class="pill">○ No game</span>
    {/if}
  </header>

  <div class="body">
    <nav class="sidebar">
      {#each nav as item (item.id)}
        <button
          class="navitem"
          class:on={ui.screen === item.id}
          onclick={() => (ui.screen = item.id)}
        >{item.label}</button>
      {/each}
    </nav>

    <main class="content">
      {#if ui.simulated && ready}
        <div class="banner">SIMULATED DATA — no game connected (mock mode). Start a dev build of your game, or run the Panel server.</div>
      {/if}
      {#if ready}
        {#if ui.screen === 'dashboard'}<Dashboard />
        {:else if ui.screen === 'live'}<LiveInspector />
        {:else if ui.screen === 'console'}<ConsoleScreen />
        {:else if ui.screen === 'build'}<BuildShip />
        {:else if ui.screen === 'settings'}<SettingsDocs />
        {/if}
      {:else}
        <p class="boot">connecting…</p>
      {/if}
    </main>
  </div>
</div>

<style>
  .app { display: flex; flex-direction: column; height: 100vh; }
  .topbar {
    display: flex; align-items: center; gap: 12px;
    padding: 10px 16px; border-bottom: 1px solid var(--line);
    background: var(--panel);
  }
  .logo { font-weight: 700; color: var(--acc); }
  .projmenu { position: relative; }
  .projbtn { cursor: pointer; }
  .projpop {
    position: absolute; top: calc(100% + 6px); left: 0; z-index: 30;
    background: var(--panel2); border: 1px solid var(--line); border-radius: 10px;
    padding: 8px; min-width: 280px; display: flex; flex-direction: column; gap: 4px;
    box-shadow: 0 12px 32px rgba(0, 0, 0, 0.45);
  }
  .projitem {
    display: flex; justify-content: space-between; gap: 10px; width: 100%;
    background: none; border: 1px solid transparent; border-radius: 8px;
    padding: 6px 10px; color: var(--txt); font-size: 12px; text-align: left; cursor: pointer;
  }
  .projitem:hover { border-color: var(--line); }
  .projitem.on { border-color: var(--acc); color: var(--acc); }
  .projadd { display: flex; gap: 6px; margin-top: 6px; }
  .projadd input {
    flex: 1; background: var(--panel); border: 1px solid var(--line); border-radius: 8px;
    padding: 5px 8px; color: var(--txt); font-size: 12px;
  }
  .projadd button {
    background: var(--acc); border: none; border-radius: 8px; padding: 5px 12px;
    color: var(--bg); font-size: 12px; font-weight: 600; cursor: pointer;
  }
  .dim { color: var(--dim); font-size: 11px; }
  .err { color: var(--bad, #f87171); font-size: 11px; margin: 2px 4px 0; }
  .pill {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 20px;
    padding: 2px 12px; font-size: 11.5px; color: var(--dim);
  }
  .pill.live { color: var(--ok); border-color: var(--ok); }
  .pill.sim { color: var(--warn); border-color: var(--warn); }
  .detach {
    background: none; border: 1px solid var(--line); border-radius: 20px;
    padding: 2px 10px; font-size: 11px; color: var(--dim); cursor: pointer;
  }
  .detach:hover { color: var(--warn); border-color: var(--warn); }
  .body { display: flex; flex: 1; min-height: 0; }
  .sidebar {
    width: 190px; border-right: 1px solid var(--line);
    padding: 10px 0; display: flex; flex-direction: column; gap: 2px;
    background: var(--panel);
  }
  .navitem {
    text-align: left; background: none; border: none; border-left: 3px solid transparent;
    border-radius: 0; padding: 8px 18px; color: var(--dim);
  }
  .navitem.on { color: var(--acc); background: var(--panel2); border-left-color: var(--acc); }
  .content { flex: 1; overflow: auto; padding: 18px 22px; }
  .banner {
    background: color-mix(in srgb, var(--warn) 12%, transparent);
    border: 1px solid var(--warn); color: var(--warn);
    border-radius: var(--radius-sm); padding: 8px 12px; margin-bottom: 14px; font-size: 12px;
  }
  .boot { color: var(--dim); padding: 20px; }
</style>
