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
        actionMsg = 'Launched game via dotnet run.';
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
      actionMsg = `Updated SDK version to ${updated}.`;
    } catch (e) {
      projError = String(e);
    }
  }

  async function removeProj(path: string): Promise<void> {
    projError = '';
    try {
      await api.removeProject(path);
      if (logPath === path) logPath = null;
      await refreshProjects();
    } catch (e) {
      projError = String(e);
    }
  }

  const activeLog = $derived(logPath ? running.find(r => r.path === logPath) ?? null : null);
</script>

<div class="layout">
  <!-- Full-width Projects Hero (Unity Hub / Cocos Dashboard style) -->
  <section class="hero">
    <Card title="Projects" desc="Create new games, launch Play mode, open in your IDE, or switch SDK versions.">
      <div class="toolbar">
        <button class="primary" onclick={() => (showNew = !showNew)}>
          {showNew ? 'Cancel' : '+ New Project'}
        </button>
        <AddProjectButton variant="secondary" label="Open Existing…" onAdded={() => void refreshProjects().catch(() => {})} />
        {#if actionMsg}<span class="okmsg">{actionMsg}</span>{/if}
      </div>

      {#if showNew}
        <div class="newbox">
          <div class="newgrid">
            <label class="field">
              <span>Project name</span>
              <input bind:value={newName} placeholder="e.g. HauntedDiner" />
            </label>
            <label class="field">
              <span>SDK version</span>
              <select bind:value={newSdk}>
                {#if sdk?.versions.length}
                  {#each sdk.versions as v (v)}<option value={v}>{v}</option>{/each}
                {:else}
                  <option value="0.1.0-sdk">0.1.0-sdk</option>
                {/if}
              </select>
            </label>
          </div>
          <label class="field">
            <span>Parent folder</span>
            <div class="rowinline">
              <input bind:value={newParent} placeholder="Default: ~/amoyfeels-projects" />
              <button class="ghost" onclick={browseNewParent}>Browse…</button>
              <button class="primary" disabled={creating} onclick={createNewProject}>
                {creating ? 'Creating…' : 'Create Project'}
              </button>
            </div>
          </label>
        </div>
      {/if}

      <div class="plist">
        {#each ui.projects as p (p.path)}
          {@const proc = runningFor(p.path)}
          <div class="prow" class:on={p.path === ui.activeProjectPath}>
            <button class="pmeta" onclick={() => switchProject(p.path)}>
              <div class="ptitle">
                <span class="pname">{p.name}</span>
                {#if p.path === ui.activeProjectPath}<Pill tone="acc">active</Pill>{/if}
                {#if proc?.alive}<Pill tone="ok">running · pid {proc.pid}</Pill>{/if}
              </div>
              <div class="ppath mono">{p.path}</div>
            </button>

            <div class="pcontrols">
              {#if sdk && sdk.versions.length > 0 && p.engineVersion !== 'source'}
                <label class="sdkwrap" title="Pinned AmoyFeels SDK version">
                  <span class="sdktag">SDK</span>
                  <select
                    class="verpick"
                    aria-label="Switch SDK version"
                    value={p.engineVersion}
                    onchange={(e) => upgradeSdk(p.path, (e.currentTarget as HTMLSelectElement).value)}
                  >
                    {#if !sdk.versions.includes(p.engineVersion)}
                      <option value={p.engineVersion}>{p.engineVersion}</option>
                    {/if}
                    {#each sdk.versions as v (v)}<option value={v}>{v}</option>{/each}
                  </select>
                </label>
              {:else}
                <Pill tone="acc">{p.engineVersion}</Pill>
              {/if}

              <div class="btngroup">
                <button class="ghost" onclick={() => openIn(p.path, 'folder')}>Finder</button>
                <button class="ghost" onclick={() => openIn(p.path, 'vscode')}>VS Code</button>
                <button class="ghost" onclick={() => openIn(p.path, 'rider')}>Rider</button>
              </div>

              {#if proc}
                <button class="ghost" onclick={() => (logPath = logPath === p.path ? null : p.path)}>
                  {logPath === p.path ? 'Hide Log' : 'Log'}
                </button>
              {/if}

              <button class={proc?.alive ? 'danger playbtn' : 'primary playbtn'} onclick={() => togglePlay(p.path)}>
                {proc?.alive ? '■ Stop' : '▶ Play'}
              </button>

              <button class="iconbtn" title="Remove from Hub list (keeps files on disk)" onclick={() => removeProj(p.path)}>×</button>
            </div>
          </div>
        {/each}
      </div>

      {#if ui.projects.length === 0}
        <p class="empty">No projects yet — click <b>+ New Project</b> or <b>Open Existing…</b> to add a game folder.</p>
      {/if}
      {#if projError}<p class="err">{projError}</p>{/if}

      {#if activeLog}
        <div class="logbox">
          <div class="loghdr">
            <span class="mono">
              {activeLog.path} · {activeLog.alive ? `running (pid ${activeLog.pid})` : `exited (${activeLog.exitCode ?? 0})`}
            </span>
            <button class="ghost" onclick={() => (logPath = null)}>Close</button>
          </div>
          <pre>{activeLog.logs.length ? activeLog.logs.join('\n') : (activeLog.alive ? '(running — waiting for stdout…)' : '(exited cleanly with no stdout)')}</pre>
        </div>
      {/if}
    </Card>
  </section>

  <!-- Balanced 2-column row underneath -->
  <div class="subgrid">
    <Card title="SDK & Environment Health" desc="Installed SDK versions, NuGet feed, Vulkan runtime, and NativeAOT toolchain.">
      {#if sdk}
        <div class="row">
          <span>SDK versions</span>
          <b class="mono">{sdk.versions.length ? sdk.versions.join(' · ') : 'none installed'}</b>
        </div>
        <div class="row">
          <span>.NET SDK</span>
          <Pill tone={sdk.dotnetVersion ? 'ok' : 'bad'}>{sdk.dotnetVersion ?? 'missing'}</Pill>
        </div>
        <div class="row">
          <span>NuGet feed</span>
          <Pill tone={sdk.feedRegistered && sdk.feedMatches ? 'ok' : 'warn'}>
            {sdk.feedRegistered ? `amoyfeels-local · ${sdk.feedPackageCount} pkg${sdk.feedMatches ? ' ✓' : ' (mismatch)'}` : 'not registered'}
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

    <Card title="Live GameLink Sessions" desc="Running dev builds with AmoyFeels.GameLink appear here for live inspection.">
      {#if error}<p class="err">{error}</p>{/if}
      {#if games.length === 0 && !error}
        <p class="empty">No live GameLink sessions detected. Click <b>▶ Play</b> above or run <code>amoyfeels run</code>.</p>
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
</div>

<style>
  .layout { display: flex; flex-direction: column; gap: 16px; max-width: 1200px; }
  .hero { width: 100%; }
  .subgrid { display: grid; grid-template-columns: repeat(auto-fit, minmax(360px, 1fr)); gap: 16px; }

  .toolbar { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 14px; align-items: center; }
  .newbox {
    background: var(--bg); border: 1px solid var(--line); border-radius: 10px;
    padding: 12px 14px; margin-bottom: 14px; display: flex; flex-direction: column; gap: 10px;
  }
  .newgrid { display: grid; grid-template-columns: 1fr 220px; gap: 10px; }
  .field { display: flex; flex-direction: column; gap: 4px; font-size: 11.5px; color: var(--dim); }
  .rowinline { display: flex; gap: 8px; }
  .rowinline input { flex: 1; }

  .plist { display: flex; flex-direction: column; gap: 8px; }
  .prow {
    display: flex; align-items: center; justify-content: space-between; gap: 16px; flex-wrap: wrap;
    border: 1px solid var(--line); border-radius: 10px; padding: 12px 14px;
    background: var(--bg); transition: border-color 0.15s ease;
  }
  .prow:hover { border-color: #365078; }
  .prow.on { border-color: var(--acc); background: color-mix(in srgb, var(--acc) 5%, var(--bg)); }

  .pmeta {
    background: none; border: none; padding: 0; text-align: left; color: var(--txt);
    cursor: pointer; flex: 1; min-width: 220px;
  }
  .pmeta:hover { color: var(--txt); }
  .ptitle { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .pname { font-size: 14px; font-weight: 700; color: var(--txt); }
  .ppath { color: var(--dim); font-size: 11px; margin-top: 3px; word-break: break-all; }

  .pcontrols { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .sdkwrap {
    display: inline-flex; align-items: center; gap: 5px;
    background: var(--panel2); border: 1px solid var(--line); border-radius: 8px;
    padding: 0 4px 0 8px; height: 30px;
  }
  .sdktag { font-size: 10.5px; color: var(--dim); font-weight: 600; letter-spacing: 0.03em; }
  .verpick {
    background: transparent; border: none; padding: 2px 4px; color: var(--acc);
    font-size: 11.5px; font-weight: 600; cursor: pointer;
  }
  .verpick:focus-visible { outline: none; }

  .btngroup { display: inline-flex; gap: 4px; }
  .primary {
    background: var(--acc); border: 1px solid var(--acc); border-radius: 8px; padding: 6px 13px;
    color: #062825; font-size: 12px; font-weight: 600; cursor: pointer; height: 30px;
    display: inline-flex; align-items: center;
  }
  .danger {
    background: var(--bad, #ef4444); border: 1px solid var(--bad, #ef4444); border-radius: 8px;
    padding: 6px 13px; color: #fff; font-size: 12px; font-weight: 600; cursor: pointer; height: 30px;
    display: inline-flex; align-items: center;
  }
  .playbtn { min-width: 78px; justify-content: center; }
  .ghost {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 8px;
    padding: 5px 10px; color: var(--txt); font-size: 11.5px; cursor: pointer; height: 30px;
    display: inline-flex; align-items: center;
  }
  .ghost:hover { border-color: var(--acc); color: var(--acc); }
  .iconbtn {
    background: transparent; border: 1px solid transparent; border-radius: 8px;
    width: 28px; height: 30px; padding: 0; color: var(--dim); font-size: 15px; cursor: pointer;
    display: inline-flex; align-items: center; justify-content: center;
  }
  .iconbtn:hover { border-color: var(--bad); color: var(--bad); }

  .logbox {
    margin-top: 12px; background: #070c16; border: 1px solid var(--line); border-radius: 8px; padding: 10px 12px;
  }
  .loghdr { display: flex; justify-content: space-between; align-items: center; font-size: 11px; color: var(--dim); margin-bottom: 8px; }
  .logbox pre { margin: 0; max-height: 180px; overflow: auto; font-size: 11px; color: #c8d4e2; white-space: pre-wrap; }

  .row {
    display: flex; justify-content: space-between; align-items: center; gap: 10px;
    padding: 8px 0; border-bottom: 1px dashed var(--line); font-size: 12.5px;
  }
  .row:last-child { border-bottom: none; }
  .when { color: var(--dim); font-size: 11px; margin-top: 2px; }
  .empty { color: var(--dim); font-size: 12px; margin-top: 8px; }
  .err { color: var(--bad, #f87171); font-size: 12px; margin-top: 8px; }
  .okmsg { color: var(--ok, #4ade80); font-size: 12px; margin-left: 6px; }
  .mono { font-family: var(--mono); font-size: 11.5px; }
</style>
