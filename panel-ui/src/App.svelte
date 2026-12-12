<script lang="ts">
  import { onMount } from 'svelte';
  import { initApi, readStoredToken } from './lib/api/index';
  import {
    api,
    attachGame,
    detachGame,
    openWorkspacePanel,
    pollLiveState,
    refreshProjects,
    refreshSdk,
    registerFocusPanel,
    setApi,
    togglePlayProject,
    ui
  } from './lib/state.svelte';
  import type { DockPanel, DockPresetId, DockRegion } from './lib/dock';
  import DockLayout from './lib/ui/DockLayout.svelte';
  import AddProjectButton from './lib/ui/AddProjectButton.svelte';
  import PlayControls from './lib/panels/PlayControls.svelte';
  import Hierarchy from './lib/panels/Hierarchy.svelte';
  import InspectorPane from './lib/panels/InspectorPane.svelte';
  import ProjectFilesPanel from './lib/panels/ProjectFilesPanel.svelte';
  import AssetPreviewPanel from './lib/panels/AssetPreviewPanel.svelte';
  import ConsolePanel from './lib/panels/ConsolePanel.svelte';
  import ProfilerPanel from './lib/panels/ProfilerPanel.svelte';
  import Dashboard from './lib/screens/Dashboard.svelte';
  import GameView from './lib/screens/GameView.svelte';
  import BuildShip from './lib/screens/BuildShip.svelte';
  import SettingsDocs from './lib/screens/SettingsDocs.svelte';

  const HIST = 120;

  let ready = $state(false);
  let projOpen = $state(false);
  let winOpen = $state(false);
  let topError = $state('');
  let playBusy = $state(false);

  let dockRef = $state<ReturnType<typeof DockLayout>>();

  let dockPanels = $state<DockPanel[]>([
    { id: 'projects', title: 'Projects', icon: '▦', region: 'center' },
    { id: 'game', title: 'Game View', icon: '▣', region: 'center' },
    { id: 'preview', title: 'Asset Preview', icon: '◫', region: 'center' },
    { id: 'profiler', title: 'Profiler & Mixer', icon: '◉', region: 'center' },
    { id: 'ship', title: 'Build & Ship', icon: '⛭', region: 'center', hidden: true },
    { id: 'settings', title: 'Settings & Agent API', icon: '⚙', region: 'center', hidden: true },
    { id: 'files', title: 'Project Files', icon: '▤', region: 'left' },
    { id: 'hierarchy', title: 'Hierarchy', icon: '⋮', region: 'left' },
    { id: 'inspector', title: 'Inspector', icon: '◈', region: 'right' },
    { id: 'console', title: 'Console & Output', icon: '›_', region: 'bottom' }
  ]);

  const activeProject = $derived(ui.projects.find(p => p.path === ui.activeProjectPath) ?? null);
  const activeRun = $derived(
    ui.activeProjectPath ? (ui.runningGames.find(r => r.path === ui.activeProjectPath) ?? null) : null
  );

  function switchProject(path: string): void {
    topError = '';
    projOpen = false;
    api.setActiveProject(path).then(refreshProjects).catch(e => (topError = String(e)));
  }

  async function onPlayStop(): Promise<void> {
    if (!ui.activeProjectPath || playBusy) return;
    playBusy = true;
    topError = '';
    try {
      const err = await togglePlayProject(ui.activeProjectPath);
      if (err) topError = err;
    } catch (e) {
      topError = String(e);
    } finally {
      playBusy = false;
    }
  }

  function applyPreset(preset: DockPresetId): void {
    dockRef?.applyPreset(preset);
    winOpen = false;
  }

  function onRegionSelect(id: string, ev: Event): void {
    dockRef?.movePanel(id, (ev.currentTarget as HTMLSelectElement).value as DockRegion);
  }

  function closeMenus(): void {
    projOpen = false;
    winOpen = false;
  }

  $effect(() => {
    registerFocusPanel(dockRef ? (id: string) => dockRef?.openPanel(id) : null);
    return () => registerFocusPanel(null);
  });

  // Single live subscription for the attached GameLink session shared by all dockable windows.
  $effect(() => {
    const g = ui.attached;
    if (!g) {
      ui.stats = null;
      ui.world = null;
      return;
    }
    ui.fpsHist = [];
    ui.msHist = [];
    const stopStats = api.streamStats(g.port, g.token, s => {
      ui.stats = s;
      ui.fpsHist = [...ui.fpsHist.slice(-(HIST - 1)), s.fps];
      ui.msHist = [...ui.msHist.slice(-(HIST - 1)), s.frameMs];
    });
    const stopLogs = api.streamLogs(g.port, g.token, 0, entries => {
      if (!ui.logsPaused) ui.logs = [...ui.logs, ...entries].slice(-250);
    });
    const stopWorld = api.streamWorld(g.port, g.token, w => {
      ui.world = w;
    });
    return () => {
      stopStats();
      stopLogs();
      stopWorld();
    };
  });

  onMount(() => {
    ui.panelToken = readStoredToken();
    let timer: ReturnType<typeof setInterval> | null = null;
    initApi().then(sel => {
      setApi(sel.api);
      ui.simulated = sel.simulated;
      ready = true;
      void refreshProjects().catch(() => {});
      void refreshSdk();
      void pollLiveState();
      timer = setInterval(() => void pollLiveState(), 1500);
    });
    return () => {
      if (timer) clearInterval(timer);
    };
  });
</script>

<svelte:window onkeydown={ev => { if (ev.key === 'Escape') closeMenus(); }} />

{#snippet panelContent(id: string)}
  {#if id === 'projects'}
    <Dashboard />
  {:else if id === 'game'}
    <GameView />
  {:else if id === 'preview'}
    <AssetPreviewPanel />
  {:else if id === 'profiler'}
    <ProfilerPanel />
  {:else if id === 'ship'}
    <BuildShip />
  {:else if id === 'settings'}
    <SettingsDocs />
  {:else if id === 'files'}
    <ProjectFilesPanel />
  {:else if id === 'hierarchy'}
    <Hierarchy />
  {:else if id === 'inspector'}
    <InspectorPane />
  {:else if id === 'console'}
    <ConsolePanel />
  {/if}
{/snippet}

<div class="app">
  {#if projOpen || winOpen}
    <button
      type="button"
      class="backdrop"
      aria-label="Close open menu"
      onclick={closeMenus}
    ></button>
  {/if}

  <header class="topbar">
    <div class="group left">
      <button class="brand" onclick={() => openWorkspacePanel('projects')} title="Focus Projects">
        ◈ AmoyFeels
      </button>

      <div class="menuwrap">
        <button
          class="pillbtn"
          onclick={() => { winOpen = false; projOpen = !projOpen; }}
        >
          <span class="dim">Project:</span>
          <b>{activeProject?.name ?? 'None'}</b>
          {#if activeProject}<span class="sdkchip">{activeProject.engineVersion}</span>{/if}
          <span class="caret">▾</span>
        </button>

        {#if projOpen}
          <div class="popover">
            <div class="pophead">Projects</div>
            {#each ui.projects as p (p.path)}
              <button
                class="popitem"
                class:on={p.path === ui.activeProjectPath}
                onclick={() => switchProject(p.path)}
              >
                <b>{p.name}</b>
                <span class="dim mono">{p.engineVersion}</span>
              </button>
            {/each}
            {#if ui.projects.length === 0}
              <p class="popempty">No projects yet — add one below.</p>
            {/if}
            <div class="popfoot">
              <AddProjectButton onAdded={() => { projOpen = false; void refreshProjects().catch(() => {}); }} />
            </div>
          </div>
        {/if}
      </div>
    </div>

    <!-- Center transport bar (Unity / Unreal / Cocos style) -->
    <div class="group center">
      <button
        class={activeRun?.alive ? 'danger transport' : 'primary transport'}
        disabled={!ready || !ui.activeProjectPath || playBusy}
        onclick={() => void onPlayStop()}
        title={activeProject ? `${activeRun?.alive ? 'Stop' : 'Play'} ${activeProject.name}` : 'Select a project first'}
      >
        {activeRun?.alive ? '■ Stop' : '▶ Play'}
      </button>

      {#if ready && ui.attached}
        <PlayControls frame={ui.stats ? ui.stats.game.frame : 0} />
        <span class="statuspill live">● {ui.attached.name} :{ui.attached.port}</span>
        <button class="ghostmini" onclick={detachGame} title="Detach live inspector">Detach</button>
      {:else if ready && !ui.simulated && ui.detectedGames.length > 0}
        <button class="ghostmini accent" onclick={() => attachGame(ui.detectedGames[0]!)}>
          ● Attach {ui.detectedGames[0]!.name}
        </button>
      {:else if ready && ui.simulated}
        <span class="statuspill sim">● Simulated</span>
      {/if}
    </div>

    <!-- Right workspace window controls -->
    <div class="group right">
      <div class="menuwrap">
        <button
          class="pillbtn"
          onclick={() => { projOpen = false; winOpen = !winOpen; }}
        >Window ▾</button>

        {#if winOpen}
          <div class="popover right">
            <div class="pophead">Layout Presets</div>
            <div class="presets">
              <button onclick={() => applyPreset('studio')}>Studio</button>
              <button onclick={() => applyPreset('play')}>Play</button>
              <button onclick={() => applyPreset('minimal')}>Minimal</button>
            </div>

            <div class="pophead">Windows</div>
            {#each dockPanels as panel (panel.id)}
              <div class="winrow">
                <label class="winchk">
                  <input
                    type="checkbox"
                    checked={!panel.hidden}
                    onchange={() => dockRef?.togglePanel(panel.id)}
                  />
                  <span>{panel.icon ? `${panel.icon} ` : ''}{panel.title}</span>
                </label>
                <select
                  aria-label={`Dock region for ${panel.title}`}
                  value={panel.region}
                  onchange={ev => onRegionSelect(panel.id, ev)}
                >
                  <option value="left">Left</option>
                  <option value="center">Center</option>
                  <option value="right">Right</option>
                  <option value="bottom">Bottom</option>
                </select>
              </div>
            {/each}

            <div class="popfoot">
              <button class="resetbtn" onclick={() => { dockRef?.resetLayout(); winOpen = false; }}>
                Reset Default Layout
              </button>
            </div>
          </div>
        {/if}
      </div>

      <button class="toolbtn" onclick={() => openWorkspacePanel('ship')} title="Build & Ship">⛭ Ship</button>
      <button class="toolbtn" onclick={() => openWorkspacePanel('settings')} title="Settings & AI Agent API">⚙</button>
    </div>
  </header>

  {#if topError}
    <div class="errbar">
      <span>{topError}</span>
      <button class="ghostmini" onclick={() => (topError = '')}>Dismiss</button>
    </div>
  {/if}

  {#if ui.simulated && ready}
    <div class="simbar">SIMULATED MODE — no Hub server connected. Start AmoyFeels Hub to manage local projects and attach dev builds.</div>
  {/if}

  <div class="workspace">
    {#if ready}
      <DockLayout
        bind:this={dockRef}
        bind:panels={dockPanels}
        storageKey="amoyfeels.hub.dock.v2"
        content={panelContent}
      />
    {:else}
      <p class="boot">Starting AmoyFeels Hub…</p>
    {/if}
  </div>
</div>

<style>
  .app {
    display: flex;
    flex-direction: column;
    height: 100vh;
    width: 100vw;
    overflow: hidden;
    background: var(--bg);
  }

  .backdrop {
    position: fixed;
    inset: 0;
    z-index: 25;
    background: transparent;
    border: none;
    padding: 0;
    border-radius: 0;
    cursor: default;
  }

  .topbar {
    position: relative;
    z-index: 30;
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    height: 44px;
    padding: 0 12px;
    background: var(--panel);
    border-bottom: 1px solid var(--line);
    flex: none;
  }

  .group {
    display: flex;
    align-items: center;
    gap: 8px;
    min-width: 0;
  }
  .group.center {
    flex: 0 1 auto;
    justify-content: center;
  }

  .brand {
    background: transparent;
    border: none;
    padding: 4px 6px;
    color: var(--acc);
    font-weight: 700;
    font-size: 13.5px;
    letter-spacing: -0.01em;
    white-space: nowrap;
  }
  .brand:hover { color: var(--txt); }

  .menuwrap { position: relative; }
  .pillbtn {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    height: 28px;
    padding: 0 10px;
    border-radius: 7px;
    font-size: 12px;
    background: var(--panel2);
    border: 1px solid var(--line);
    color: var(--txt);
    white-space: nowrap;
  }
  .sdkchip {
    font-family: var(--mono);
    font-size: 10.5px;
    color: var(--acc);
    background: color-mix(in srgb, var(--acc) 12%, transparent);
    border-radius: 5px;
    padding: 0 5px;
  }
  .caret { color: var(--dim); font-size: 10px; }

  .transport {
    height: 28px;
    padding: 0 14px;
    font-size: 12px;
    display: inline-flex;
    align-items: center;
    gap: 5px;
    white-space: nowrap;
  }

  .statuspill {
    display: inline-flex;
    align-items: center;
    height: 24px;
    padding: 0 10px;
    border-radius: 16px;
    font-size: 11px;
    border: 1px solid var(--line);
    background: var(--panel2);
    white-space: nowrap;
  }
  .statuspill.live { color: var(--ok); border-color: var(--ok); }
  .statuspill.sim { color: var(--warn); border-color: var(--warn); }

  .ghostmini {
    height: 24px;
    padding: 0 9px;
    font-size: 11px;
    border-radius: 6px;
    background: transparent;
    border: 1px solid var(--line);
    color: var(--dim);
  }
  .ghostmini.accent { color: var(--ok); border-color: var(--ok); }

  .toolbtn {
    height: 28px;
    padding: 0 10px;
    font-size: 12px;
    border-radius: 7px;
    white-space: nowrap;
  }

  .popover {
    position: absolute;
    top: calc(100% + 6px);
    left: 0;
    z-index: 40;
    min-width: 280px;
    background: var(--panel2);
    border: 1px solid var(--line-hi);
    border-radius: 10px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    gap: 4px;
    box-shadow: 0 14px 36px rgba(0, 0, 0, 0.55);
  }
  .popover.right {
    left: auto;
    right: 0;
    min-width: 295px;
  }
  .pophead {
    font-size: 10px;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: var(--dim);
    padding: 4px 6px 2px;
  }
  .popitem {
    display: flex;
    justify-content: space-between;
    align-items: center;
    gap: 10px;
    width: 100%;
    background: transparent;
    border: 1px solid transparent;
    border-radius: 7px;
    padding: 6px 8px;
    text-align: left;
    font-size: 12px;
  }
  .popitem:hover { background: var(--panel); border-color: var(--line); color: var(--txt); }
  .popitem.on { border-color: var(--acc); color: var(--acc); }
  .popempty { color: var(--dim); font-size: 11.5px; padding: 6px; }
  .popfoot { margin-top: 6px; padding-top: 6px; border-top: 1px solid var(--line); display: flex; gap: 6px; }

  .presets { display: grid; grid-template-columns: repeat(3, 1fr); gap: 6px; padding: 2px 4px 6px; }
  .presets button { padding: 4px 6px; font-size: 11px; }

  .winrow {
    display: grid;
    grid-template-columns: 1fr auto;
    align-items: center;
    gap: 8px;
    padding: 3px 6px;
    font-size: 11.5px;
  }
  .winchk { display: flex; align-items: center; gap: 7px; cursor: pointer; }
  .winrow select { font-size: 10.5px; padding: 2px 5px; }
  .resetbtn { width: 100%; font-size: 11.5px; }

  .errbar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    padding: 5px 12px;
    background: color-mix(in srgb, var(--bad) 14%, var(--panel));
    border-bottom: 1px solid var(--bad);
    color: var(--bad);
    font-size: 11.5px;
  }
  .simbar {
    padding: 5px 12px;
    background: color-mix(in srgb, var(--warn) 12%, var(--panel));
    border-bottom: 1px solid var(--warn);
    color: var(--warn);
    font-size: 11.5px;
  }

  .workspace {
    flex: 1;
    min-height: 0;
    min-width: 0;
    display: flex;
  }
  .boot { color: var(--dim); padding: 24px; }
  .dim { color: var(--dim); }
</style>
