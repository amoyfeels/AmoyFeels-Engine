<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import AddProjectButton from '../ui/AddProjectButton.svelte';
  import { api, ui, refreshProjects } from '../state.svelte';
  import type { GameLinkInfo, RunningGame, SdkStatus } from '../api/types';

  let games = $state<GameLinkInfo[]>([]);
  let sdk = $state<SdkStatus | null>(null);
  let running = $state<RunningGame[]>([]);
  let error = $state('');
  let projError = $state('');
  let actionMsg = $state('');

  // New Project drawer state
  let showNew = $state(false);
  let newName = $state('');
  let newParent = $state('');
  let newSdk = $state('');
  let creating = $state(false);

  // Selected running log viewer
  let logPath = $state<string | null>(null);

  function runningFor(path: string): RunningGame | undefined {
    return running.find(r => r.path === path);
  }

  async function pollLive(): Promise<void> {
    try { games = await api.games(); } catch { /* ignore */ }
    try { running = await api.runningProjects(); } catch { /* ignore */ }
  }

  onMount(() => {
    void pollLive();
    refreshProjects().catch(e => (projError = String(e)));
    api.sdkStatus().then(s => {
      sdk = s;
      if (!newSdk && s.versions.length > 0) newSdk = s.versions[0]!;
    }).catch(() => {});
    const id = setInterval(() => void pollLive(), 1500);
    return () => clearInterval(id);
  });

  function attach(g: GameLinkInfo): void {
    ui.attached = g;
    ui.screen = 'live';
  }

  function switchProject(path: string): void {
    projError = '';
    api.setActiveProject(path).then(refreshProjects).catch(e => (projError = String(e)));
  }

  async function browseNewParent(): Promise<void> {
    try {
      const r = await api.nativeBrowse();
      if (!r.cancelled && r.path) newParent = r.path;
    } catch (e) {
      projError = String(e);
    }
  }

  async function createNewProject(): Promise<void> {
    if (!newName.trim()) { projError = 'Enter a project name.'; return; }
    creating = true;
    projError = '';
    try {
      await api.createProject(newName.trim(), newParent.trim(), newSdk || undefined);
      await refreshProjects();
      actionMsg = `Created project '${newName.trim()}'.`;
      newName = '';
      showNew = false;
    } catch (e) {
      projError = String(e);
    } finally {
      creating = false;
    }
  }

  async function togglePlay(path: string): Promise<void> {
    projError = '';
    const r = runningFor(path);
    try {
      if (r?.alive) {
        await api.stopProject(path);
        actionMsg = 'Stopped game process.';
      } else {
        await api.playProject(path);
        logPath = path;
        actionMsg = 'Started game (`dotnet run`).';
      }
      await pollLive();
      await refreshProjects();
    } catch (e) {
      projError = String(e);
    }
  }

  async function openIn(path: string, target: 'folder' | 'vscode' | 'rider'): Promise<void> {
    projError = '';
    try {
      await api.openProject(path, target);
    } catch (e) {
      projError = String(e);
    }
  }

  async function upgradeSdk(path: string, version: string): Promise<void> {
    if (!version) return;
    projError = '';
    try {
      const updated = await api.upgradeProjectSdk(path, version);
      await refreshProjects();
      actionMsg = `Updated project SDK pin to ${updated}.`;
    } catch (e) {
      projError = String(e);
    }
  }

  async function removeProj(path: string): Promise<void> {
    projError = '';
    try {
      await api.removeProject(path);
      await refreshProjects();
    } catch (e) {
      projError = String(e);
    }
  }

  const activeLog = $derived(logPath ? running.find(r => r.path === logPath) ?? null : null);
</script>

<div class="grid">
  <Card title="Projects" desc="Create, launch, open in your IDE, or switch SDK versions.">
    <div class="toolbar">
      <button class="primary" onclick={() => (showNew = !showNew)}>
        {showNew ? 'Cancel' : '+ New Project'}
      </button>
      <AddProjectButton onAdded={() => void refreshProjects().catch(() => {})} />
    </div>

    {#if showNew}
      <div class="newbox">
        <input bind:value={newName} placeholder="Project name (e.g. HauntedDiner)" />
        <div class="rowinline">
          <input bind:value={newParent} placeholder="Parent folder (default: ~/amoyfeels-projects)" />
          <button class="ghost" onclick={browseNewParent}>Browse…</button>
        </div>
        <div class="rowinline">
          <select bind:value={newSdk}>
            {#if sdk?.versions.length}
              {#each sdk.versions as v (v)}<option value={v}>SDK {v}</option>{/each}
            {:else}
              <option value="0.1.0-sdk">SDK 0.1.0-sdk</option>
            {/if}
          </select>
          <button class="primary" disabled={creating} onclick={createNewProject}>
            {creating ? 'Creating…' : 'Create & Open'}
          </button>
        </div>
      </div>
    {/if}

    {#each ui.projects as p (p.path)}
      {@const proc = runningFor(p.path)}
      <div class="pcard" class:on={p.path === ui.activeProjectPath}>
        <button class="phead" onclick={() => switchProject(p.path)}>
          <div>
            <b>{p.name}</b>
            <Pill tone="acc">{p.engineVersion}</Pill>
            {#if p.path === ui.activeProjectPath}<Pill tone="ok">active</Pill>{/if}
            {#if proc?.alive}<Pill tone="ok">running · pid {proc.pid}</Pill>{/if}
            <div class="when">{p.path}</div>
          </div>
        </button>
        <div class="pactions">
          <button class={proc?.alive ? 'danger' : 'primary'} onclick={() => togglePlay(p.path)}>
            {proc?.alive ? '■ Stop' : '▶ Play'}
          </button>
          <button class="ghost" onclick={() => openIn(p.path, 'folder')}>Folder</button>
          <button class="ghost" onclick={() => openIn(p.path, 'vscode')}>VS Code</button>
          <button class="ghost" onclick={() => openIn(p.path, 'rider')}>Rider</button>
          {#if proc}
            <button class="ghost" onclick={() => (logPath = logPath === p.path ? null : p.path)}>
              {logPath === p.path ? 'Hide Log' : 'Log'}
            </button>
          {/if}
          {#if sdk && sdk.versions.length > 0 && p.engineVersion !== 'source'}
            <select
              class="verpick"
              aria-label="Switch SDK version"
              value={p.engineVersion}
              onchange={(e) => upgradeSdk(p.path, (e.currentTarget as HTMLSelectElement).value)}
            >
              {#if !sdk.versions.includes(p.engineVersion)}
                <option value={p.engineVersion}>{p.engineVersion}</option>
              {/if}
              {#each sdk.versions as v (v)}<option value={v}>SDK {v}</option>{/each}
            </select>
          {/if}
          <button class="ghost del" title="Remove from Hub list" onclick={() => removeProj(p.path)}>×</button>
        </div>
      </div>
    {/each}

    {#if ui.projects.length === 0}
      <p class="empty">No projects yet — click <b>+ New Project</b> or add an existing folder (like <code>night-shift</code>).</p>
    {/if}
    {#if actionMsg}<p class="okmsg">{actionMsg}</p>{/if}
    {#if projError}<p class="err">{projError}</p>{/if}

    {#if activeLog}
      <div class="logbox">
        <div class="loghdr">
          <span>Output — {activeLog.path} ({activeLog.alive ? `pid ${activeLog.pid}` : `exited ${activeLog.exitCode}`})</span>
          <button class="ghost" onclick={() => (logPath = null)}>Close</button>
        </div>
        <pre>{activeLog.logs.join('\n') || '(waiting for output…)'}</pre>
      </div>
    {/if}
  </Card>

  <Card title="SDK & Environment Health" desc="Live check of installed SDK versions, NuGet feed, Vulkan, and AOT toolchain.">
    {#if sdk}
      <div class="row">
        <span>SDK versions</span>
        <b>{sdk.versions.length ? sdk.versions.join(' · ') : 'none installed'}</b>
      </div>
      <div class="row">
        <span>.NET SDK</span>
        <Pill tone={sdk.dotnetVersion ? 'ok' : 'bad'}>{sdk.dotnetVersion ?? 'missing'}</Pill>
      </div>
      <div class="row">
        <span>NuGet feed</span>
        <Pill tone={sdk.feedRegistered && sdk.feedMatches ? 'ok' : 'warn'}>
          {sdk.feedRegistered ? `amoyfeels-local · ${sdk.feedPackageCount} pkg${sdk.feedMatches ? ' ✓' : ' (path mismatch)'}` : 'not registered'}
        </Pill>
      </div>
      <div class="row">
        <span>Vulkan runtime</span>
        <Pill tone={sdk.vulkanOk ? 'ok' : 'bad'}>{sdk.vulkanStatus}</Pill>
      </div>
      <div class="row">
        <span>AOT toolchain</span>
        <Pill tone={sdk.aotToolchain ? 'ok' : 'warn'}>{sdk.aotToolchain ? 'ready ✓' : 'not found'}</Pill>
      </div>
      <div class="row">
        <span>Host RID</span>
        <span class="mono">{sdk.hostRid}</span>
      </div>
    {:else}
      <p class="empty">Checking local SDK…</p>
    {/if}
  </Card>

  <Card title="Live GameLink Sessions" desc="Running dev builds announce themselves over GameLink — attach to inspect.">
    {#if error}<p class="err">{error}</p>{/if}
    {#if games.length === 0 && !error}
      <p class="empty">No live GameLink sessions. Hit <b>▶ Play</b> on a project or run <code>amoyfeels run</code>.</p>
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
</div>

<style>
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(360px, 1fr)); gap: 16px; }
  .toolbar { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; align-items: center; }
  .newbox {
    background: var(--panel); border: 1px solid var(--line); border-radius: 10px;
    padding: 10px; margin-bottom: 12px; display: flex; flex-direction: column; gap: 8px;
  }
  .rowinline { display: flex; gap: 6px; }
  .newbox input, .newbox select {
    flex: 1; background: var(--panel2); border: 1px solid var(--line); border-radius: 7px;
    padding: 6px 9px; color: var(--txt); font-size: 12px;
  }
  .pcard {
    border: 1px solid var(--line); border-radius: 10px; padding: 10px 12px; margin-bottom: 8px;
    background: var(--panel); display: flex; flex-direction: column; gap: 8px;
  }
  .pcard.on { border-color: var(--acc); }
  .phead {
    background: none; border: none; padding: 0; text-align: left; color: var(--txt); cursor: pointer;
  }
  .pactions { display: flex; flex-wrap: wrap; gap: 6px; align-items: center; }
  .primary {
    background: var(--acc); border: none; border-radius: 7px; padding: 5px 11px;
    color: var(--bg); font-size: 11.5px; font-weight: 600; cursor: pointer;
  }
  .danger {
    background: var(--bad, #ef4444); border: none; border-radius: 7px; padding: 5px 11px;
    color: #fff; font-size: 11.5px; font-weight: 600; cursor: pointer;
  }
  .ghost {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 7px;
    padding: 4px 9px; color: var(--txt); font-size: 11.5px; cursor: pointer;
  }
  .ghost:hover { border-color: var(--acc); color: var(--acc); }
  .ghost.del { margin-left: auto; color: var(--dim); }
  .verpick {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 7px;
    padding: 4px 7px; color: var(--txt); font-size: 11px;
  }
  .logbox {
    margin-top: 10px; background: #070c16; border: 1px solid var(--line); border-radius: 8px; padding: 8px;
  }
  .loghdr { display: flex; justify-content: space-between; align-items: center; font-size: 11px; color: var(--dim); margin-bottom: 6px; }
  .logbox pre { margin: 0; max-height: 180px; overflow: auto; font-size: 11px; color: #c8d4e2; white-space: pre-wrap; }
  .row {
    display: flex; justify-content: space-between; align-items: center; gap: 10px;
    padding: 8px 0; border-bottom: 1px dashed var(--line); font-size: 12.5px;
  }
  .row:last-child { border-bottom: none; }
  .when { color: var(--dim); font-size: 11px; margin-top: 2px; }
  .empty, .err, .okmsg { font-size: 12px; margin-top: 8px; }
  .empty { color: var(--dim); }
  .err { color: var(--bad, #f87171); }
  .okmsg { color: var(--ok, #34d399); }
  .mono { font-family: monospace; font-size: 11.5px; }
</style>
