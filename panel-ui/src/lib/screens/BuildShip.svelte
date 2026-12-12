<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api, ui } from '../state.svelte';
  import type { ShipResult, SigningStatus } from '../api/types';

  let signing = $state<SigningStatus | null>(null);
  let rid = $state('osx-arm64');
  let hardened = $state(true);
  let shipping = $state(false);
  let shipResult = $state<ShipResult | null>(null);
  let shipError = $state('');

  const activeProject = $derived(ui.projects.find(p => p.path === ui.activeProjectPath) ?? null);

  onMount(() => {
    api.signing().then(s => (signing = s)).catch(() => (signing = { appleEnv: false, signingId: false }));
    if (ui.sdk?.hostRid) rid = ui.sdk.hostRid;
  });

  const targets = [
    { id: 'osx-arm64', label: 'macOS (Apple Silicon)', note: 'codesign + hardened runtime + notarize' },
    { id: 'win-x64', label: 'Windows x64', note: '/GUARD:CF, ASLR/DEP, no PDB' },
    { id: 'win-arm64', label: 'Windows arm64', note: 'same hardening' },
    { id: 'linux-x64', label: 'Linux x64', note: 'RELRO/PIE, stripped' },
    { id: 'linux-arm64', label: 'Linux arm64', note: 'same hardening' }
  ];

  async function runShip(): Promise<void> {
    if (!activeProject) { shipError = 'Select an active project first.'; return; }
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

<div class="wrap">
  <div class="grid">
    <Card title="Ship Active Project" desc="One-click hardened NativeAOT release build for your selected game.">
      {#if activeProject}
        <p class="active">Project: <b>{activeProject.name}</b> <span class="dim mono">({activeProject.path})</span></p>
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
        <p class="dim">Select an active project in the <b>Projects</b> tab to publish a standalone release build.</p>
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

    <Card title="Signing Status" desc="Env presence only — secrets are never read or shown.">
      {#if signing}
        <div class="signrow">
          <Pill tone={signing.appleEnv ? 'ok' : 'bad'}>APPLE_* env {signing.appleEnv ? 'present' : 'missing'}</Pill>
          <Pill tone={signing.signingId ? 'ok' : 'bad'}>signing identity {signing.signingId ? 'present' : 'missing'}</Pill>
        </div>
        <p class="dim mt">Unsigned builds run fine for local testing; Gatekeeper/SmartScreen warn on distribution until signed.</p>
      {/if}
    </Card>

    <Card title="Target Matrix" desc="NativeAOT release targets — each OS builds its own RID natively.">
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
</div>

<style>
  .wrap { padding: 14px; }
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: 14px; }
  .active { font-size: 12px; margin-bottom: 10px; }
  .controls { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
  .chk { display: flex; align-items: center; gap: 5px; font-size: 12px; }
  .shipout { margin-top: 12px; display: flex; flex-direction: column; gap: 8px; }
  .shipout pre {
    margin: 0; max-height: 200px; overflow: auto; background: #070d18;
    border: 1px solid var(--line); border-radius: 7px; padding: 8px; font-size: 11px; color: #c8d4e2;
  }
  table { border-collapse: collapse; width: 100%; }
  th, td { border: 1px solid var(--line); padding: 6px 9px; text-align: left; font-size: 11.5px; }
  th { background: var(--panel2); color: var(--acc); font-weight: 600; }
  .signrow { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
  .dim { color: var(--dim); font-size: 12px; }
  .mt { margin-top: 8px; }
  .err { color: var(--bad); font-size: 12px; margin-top: 8px; }
</style>
