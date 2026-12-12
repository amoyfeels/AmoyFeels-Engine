<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api, ui } from '../state.svelte';
  import type { BuildStatus, ShipResult, SigningStatus } from '../api/types';

  let status = $state<BuildStatus | null>(null);
  let signing = $state<SigningStatus | null>(null);
  let rid = $state('osx-arm64');
  let hardened = $state(true);
  let shipping = $state(false);
  let shipResult = $state<ShipResult | null>(null);
  let shipError = $state('');

  const activeProject = $derived(ui.projects.find(p => p.path === ui.activeProjectPath) ?? null);

  onMount(() => {
    api.buildStatus().then(s => (status = s)).catch(() => (status = { note: 'unavailable' }));
    api.signing().then(s => (signing = s)).catch(() => (signing = { appleEnv: false, signingId: false }));
    api.sdkStatus().then(s => { if (s.hostRid) rid = s.hostRid; }).catch(() => {});
  });

  const targets = [
    { id: 'osx-arm64', label: 'macOS (Apple Silicon)', note: 'codesign + hardened runtime + notarize' },
    { id: 'win-x64', label: 'Windows x64', note: '/GUARD:CF, ASLR/DEP, no PDB' },
    { id: 'win-arm64', label: 'Windows arm64', note: 'same hardening' },
    { id: 'linux-x64', label: 'Linux x64', note: 'RELRO/PIE, stripped' },
    { id: 'linux-arm64', label: 'Linux arm64', note: 'same hardening' }
  ];

  async function runShip(): Promise<void> {
    if (!activeProject) { shipError = 'Select an active project on the Dashboard first.'; return; }
    shipping = true;
    shipError = '';
    shipResult = null;
    try {
      shipResult = await api.shipProject(activeProject.path, rid, hardened);
      if (!shipResult.ok) shipError = shipResult.error ?? 'Ship failed';
    } catch (e) {
      shipError = String(e);
    } finally {
      shipping = false;
    }
  }

  function fmtSize(n: number): string {
    return n >= 1e6 ? `${(n / 1e6).toFixed(1)} MB` : `${(n / 1e3).toFixed(0)} KB`;
  }
</script>

<div class="grid">
  <Card title="Ship Active Project" desc="One-click hardened NativeAOT release build for your selected game.">
    {#if activeProject}
      <p class="active">Project: <b>{activeProject.name}</b> <span class="dim">({activeProject.path})</span></p>
      <div class="controls">
        <select bind:value={rid}>
          {#each targets as t (t.id)}<option value={t.id}>{t.label} ({t.id})</option>{/each}
        </select>
        <label class="chk">
          <input type="checkbox" bind:checked={hardened} />
          Hardened NativeAOT
        </label>
        <button class="primary" disabled={shipping} onclick={runShip}>
          {shipping ? 'Publishing…' : '⛭ Build & Ship'}
        </button>
      </div>
    {:else}
      <p class="dim">Select an active project on the <b>Dashboard</b> to publish a standalone release build.</p>
    {/if}

    {#if shipError}<p class="err">{shipError}</p>{/if}
    {#if shipResult}
      <div class="shipout">
        <div class="signrow">
          <Pill tone={shipResult.ok ? 'ok' : 'bad'}>{shipResult.ok ? 'Succeeded' : `Failed (exit ${shipResult.exitCode})`}</Pill>
          <span class="mono">{shipResult.outputDir}</span>
        </div>
        {#if shipResult.artifacts.length}
          <table>
            <thead><tr><th>File</th><th>Size</th></tr></thead>
            <tbody>
              {#each shipResult.artifacts as a (a.name)}
                <tr><td class="mono">{a.name}</td><td>{fmtSize(a.size)}</td></tr>
              {/each}
            </tbody>
          </table>
        {/if}
        <pre>{shipResult.log}</pre>
      </div>
    {/if}
  </Card>

  <Card title="Signing status" desc="Env presence only — secrets are never read or shown.">
    {#if signing}
      <div class="signrow">
        <Pill tone={signing.appleEnv ? 'ok' : 'bad'}>APPLE_* env {signing.appleEnv ? 'present' : 'missing'}</Pill>
        <Pill tone={signing.signingId ? 'ok' : 'bad'}>signing identity {signing.signingId ? 'present' : 'missing'}</Pill>
      </div>
      <p class="dim">Unsigned builds run fine for development; Gatekeeper/SmartScreen will warn on distribution until signed.</p>
    {/if}
  </Card>

  <Card title="Target matrix" desc="NativeAOT release targets — each OS builds its own RID natively.">
    <table>
      <thead><tr><th>Target</th><th>Hardening</th></tr></thead>
      <tbody>
        {#each targets as t (t.id)}
          <tr><td class="mono">{t.id}</td><td>{t.note}</td></tr>
        {/each}
      </tbody>
    </table>
  </Card>
</div>

<style>
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 16px; }
  .active { font-size: 12.5px; margin: 0 0 10px; }
  .controls { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
  .controls select {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 7px;
    padding: 6px 9px; color: var(--txt); font-size: 12px;
  }
  .chk { display: flex; align-items: center; gap: 5px; font-size: 12px; color: var(--txt); }
  .primary {
    background: var(--acc); border: none; border-radius: 7px; padding: 6px 14px;
    color: var(--bg); font-size: 12px; font-weight: 600; cursor: pointer;
  }
  .shipout { margin-top: 12px; display: flex; flex-direction: column; gap: 8px; }
  .shipout pre {
    margin: 0; max-height: 200px; overflow: auto; background: #070c16;
    border: 1px solid var(--line); border-radius: 8px; padding: 8px; font-size: 11px; color: #c8d4e2;
  }
  table { border-collapse: collapse; width: 100%; }
  th, td { border: 1px solid var(--line); padding: 6px 10px; text-align: left; font-size: 11.5px; }
  th { background: var(--panel2); color: var(--acc); font-weight: 600; }
  .signrow { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
  .dim { color: var(--dim); font-size: 12px; }
  .err { color: var(--bad, #f87171); font-size: 12px; margin-top: 8px; }
  .mono { font-family: monospace; font-size: 11px; }
</style>
