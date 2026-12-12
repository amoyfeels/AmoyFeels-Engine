<script lang="ts">
  // Projects & SDK panel — Unity Hub / Cocos Dashboard view inside the unified workspace.
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import AddProjectButton from '../ui/AddProjectButton.svelte';
  import {
    api,
    attachGame,
    openWorkspacePanel,
    refreshProjects,
    refreshSdk,
    togglePlayProject,
    ui
  } from '../state.svelte';
  import type { RunningGame } from '../api/types';

  let projError = $state('');
  let actionMsg = $state('');

  // New Project inline drawer
  let showNew = $state(false);
  let newName = $state('');
  let newParent = $state('');
  let newSdk = $state('');
  let creating = $state(false);

  $effect(() => {
    if (!newSdk && ui.sdk?.versions.length) {
      newSdk = ui.sdk.versions[0]!;
    }
  });

  function runningFor(path: string): RunningGame | undefined {
    return ui.runningGames.find(r => r.path === path);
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
      actionMsg = `Created '${newName.trim()}'.`;
      newName = '';
      showNew = false;
    } catch (e) {
      projError = String(e);
    } finally {
      creating = false;
    }
  }

  async function onTogglePlay(path: string): Promise<void> {
    projError = '';
    try {
      const err = await togglePlayProject(path);
      if (err) projError = err;
    } catch (e) {
      projError = String(e);
    }
  }

  function showLogInConsole(path: string): void {
    ui.outputProjectPath = path;
    ui.consoleTab = 'output';
    openWorkspacePanel('console');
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
      actionMsg = `Pinned SDK updated to ${updated}.`;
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
</script>

<div class="layout">
  <Card title="Projects" desc="Create games, launch Play mode, open in your IDE, or switch pinned SDK versions.">
    <div class="toolbar">
      <button class="primary" onclick={() => (showNew = !showNew)}>
        {showNew ? 'Cancel' : '+ New Project'}
      </button>
      <AddProjectButton variant="secondary" label="Open Existing…" onAdded={() => void refreshProjects().catch(() => {})} />
      <button class="ghost" onclick={() => void refreshSdk()}>↻ Refresh SDK</button>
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
              {#if ui.sdk?.versions.length}
                {#each ui.sdk.versions as v (v)}<option value={v}>{v}</option>{/each}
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
            {#if ui.sdk && ui.sdk.versions.length > 0 && p.engineVersion !== 'source'}
              <label class="sdkwrap" title="Pinned AmoyFeels SDK version">
                <span class="sdktag">SDK</span>
                <select
                  class="verpick"
                  aria-label="Switch SDK version"
                  value={p.engineVersion}
                  onchange={e => upgradeSdk(p.path, (e.currentTarget as HTMLSelectElement).value)}
                >
                  {#if !ui.sdk.versions.includes(p.engineVersion)}
                    <option value={p.engineVersion}>{p.engineVersion}</option>
                  {/if}
                  {#each ui.sdk.versions as v (v)}<option value={v}>{v}</option>{/each}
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
              <button class="ghost" onclick={() => showLogInConsole(p.path)}>Output</button>
            {/if}

            <button class={proc?.alive ? 'danger playbtn' : 'primary playbtn'} onclick={() => void onTogglePlay(p.path)}>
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
  </Card>

  <div class="subgrid">
    <Card title="SDK & Environment Health" desc="Installed SDK versions, NuGet feed, Vulkan runtime, and NativeAOT toolchain.">
      {#if ui.sdk}
        <div class="row">
          <span>SDK versions</span>
          <b class="mono">{ui.sdk.versions.length ? ui.sdk.versions.join(' · ') : 'none installed'}</b>
        </div>
        <div class="row">
          <span>.NET SDK</span>
          <Pill tone={ui.sdk.dotnetVersion ? 'ok' : 'bad'}>{ui.sdk.dotnetVersion ?? 'missing'}</Pill>
        </div>
        <div class="row">
          <span>NuGet feed</span>
          <Pill tone={ui.sdk.feedRegistered && ui.sdk.feedMatches ? 'ok' : 'warn'}>
            {ui.sdk.feedRegistered ? `amoyfeels-local · ${ui.sdk.feedPackageCount} pkg${ui.sdk.feedMatches ? ' ✓' : ' (mismatch)'}` : 'not registered'}
          </Pill>
        </div>
        <div class="row">
          <span>Vulkan runtime</span>
          <Pill tone={ui.sdk.vulkanOk ? 'ok' : 'bad'}>{ui.sdk.vulkanStatus}</Pill>
        </div>
        <div class="row">
          <span>AOT toolchain</span>
          <Pill tone={ui.sdk.aotToolchain ? 'ok' : 'warn'}>{ui.sdk.aotToolchain ? 'ready ✓' : 'not found'}</Pill>
        </div>
        <div class="row">
          <span>Host RID</span>
          <span class="mono">{ui.sdk.hostRid}</span>
        </div>
      {:else}
        <p class="empty">Checking local SDK…</p>
      {/if}
    </Card>

    <Card title="Live GameLink Sessions" desc="Running dev builds with AmoyFeels.GameLink auto-attach or can be switched here.">
      {#if ui.detectedGames.length === 0}
        <p class="empty">No live GameLink sessions detected. Click <b>▶ Play</b> or run <code>amoyfeels run</code>.</p>
      {/if}
      {#each ui.detectedGames as g (g.port)}
        <div class="row">
          <div>
            <b>{g.name}</b> <Pill tone="acc">pid {g.pid}</Pill> <Pill>:{g.port}</Pill>
            <div class="when">started {new Date(g.startedAt).toLocaleTimeString()}</div>
          </div>
          {#if ui.attached?.port === g.port}
            <Pill tone="ok">attached ✓</Pill>
          {:else}
            <button class="primary" onclick={() => attachGame(g)}>Attach</button>
          {/if}
        </div>
      {/each}
    </Card>
  </div>
</div>

<style>
  .layout { display: flex; flex-direction: column; gap: 14px; padding: 14px; }
  .subgrid { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 14px; }

  .toolbar { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; align-items: center; }
  .newbox {
    background: var(--bg); border: 1px solid var(--line); border-radius: 9px;
    padding: 12px; margin-bottom: 12px; display: flex; flex-direction: column; gap: 10px;
  }
  .newgrid { display: grid; grid-template-columns: 1fr 200px; gap: 10px; }
  .field { display: flex; flex-direction: column; gap: 4px; font-size: 11.5px; color: var(--dim); }
  .rowinline { display: flex; gap: 8px; }
  .rowinline input { flex: 1; }

  .plist { display: flex; flex-direction: column; gap: 8px; }
  .prow {
    display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap;
    border: 1px solid var(--line); border-radius: 9px; padding: 10px 12px;
    background: var(--bg); transition: border-color 0.14s ease;
  }
  .prow:hover { border-color: var(--line-hi); }
  .prow.on { border-color: var(--acc); background: color-mix(in srgb, var(--acc) 5%, var(--bg)); }

  .pmeta {
    background: none; border: none; padding: 0; text-align: left; color: var(--txt);
    cursor: pointer; flex: 1; min-width: 190px;
  }
  .pmeta:hover { color: var(--txt); }
  .ptitle { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .pname { font-size: 13.5px; font-weight: 700; color: var(--txt); }
  .ppath { color: var(--dim); font-size: 11px; margin-top: 2px; word-break: break-all; }

  .pcontrols { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; }
  .sdkwrap {
    display: inline-flex; align-items: center; gap: 4px;
    background: var(--panel2); border: 1px solid var(--line); border-radius: 7px;
    padding: 0 4px 0 8px; height: 28px;
  }
  .sdktag { font-size: 10px; color: var(--dim); font-weight: 700; letter-spacing: 0.04em; }
  .verpick {
    background: transparent; border: none; padding: 2px 4px; color: var(--acc);
    font-size: 11.5px; font-weight: 600; cursor: pointer;
  }
  .verpick:focus-visible { outline: none; }

  .btngroup { display: inline-flex; gap: 4px; }
  .playbtn { min-width: 72px; height: 28px; padding: 0 11px; font-size: 11.5px; }
  .ghost {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 7px;
    padding: 0 9px; color: var(--txt); font-size: 11.5px; height: 28px;
    display: inline-flex; align-items: center;
  }
  .iconbtn {
    background: transparent; border: 1px solid transparent; border-radius: 7px;
    width: 26px; height: 28px; padding: 0; color: var(--dim); font-size: 15px;
    display: inline-flex; align-items: center; justify-content: center;
  }
  .iconbtn:hover { border-color: var(--bad); color: var(--bad); }

  .row {
    display: flex; justify-content: space-between; align-items: center; gap: 10px;
    padding: 7px 0; border-bottom: 1px dashed var(--line); font-size: 12px;
  }
  .row:last-child { border-bottom: none; }
  .when { color: var(--dim); font-size: 10.5px; margin-top: 2px; }
  .empty { color: var(--dim); font-size: 12px; margin-top: 6px; }
  .err { color: var(--bad); font-size: 12px; margin-top: 8px; }
  .okmsg { color: var(--ok); font-size: 12px; margin-left: 4px; }
</style>
