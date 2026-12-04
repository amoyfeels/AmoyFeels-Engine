<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api } from '../state.svelte';
  import type { BuildStatus, SigningStatus } from '../api/types';

  let status = $state<BuildStatus | null>(null);
  let signing = $state<SigningStatus | null>(null);

  onMount(() => {
    api.buildStatus().then(s => (status = s)).catch(() => (status = { note: 'unavailable' }));
    api.signing().then(s => (signing = s)).catch(() => (signing = { appleEnv: false, signingId: false }));
  });

  const targets = [
    { id: 'osx-arm64', label: 'macOS (Apple Silicon)', note: 'codesign + hardened runtime + notarize' },
    { id: 'win-x64', label: 'Windows x64', note: '/GUARD:CF, ASLR/DEP, no PDB' },
    { id: 'win-arm64', label: 'Windows arm64', note: 'same hardening' },
    { id: 'linux-x64', label: 'Linux x64', note: 'RELRO/PIE, stripped' },
    { id: 'linux-arm64', label: 'Linux arm64', note: 'same hardening' }
  ];

  function fmtSize(n: number): string {
    return n >= 1e6 ? `${(n / 1e6).toFixed(1)} MB` : `${(n / 1e3).toFixed(0)} KB`;
  }
</script>

<div class="grid">
  <Card title="Artifacts" desc="From the publish/installer output directories.">
    {#if status?.artifacts?.length}
        <table>
          <thead><tr><th>Artifact</th><th>Size</th><th>Built</th></tr></thead>
          <tbody>
            {#each status.artifacts as a (a.name)}
          <tr><td class="mono">{a.name}</td><td>{fmtSize(a.size)}</td><td>{new Date(a.when).toLocaleString()}</td></tr>
          {/each}
          </tbody>
        </table>
    {:else}
      <p class="dim">{status?.note ?? 'no artifacts yet — run the publish matrix'}</p>
    {/if}
  </Card>

  <Card title="Signing status" desc="Honest report — env presence only, secrets are never read or shown.">
    {#if signing}
      <div class="signrow">
        <Pill tone={signing.appleEnv ? 'ok' : 'bad'}>APPLE_* env {signing.appleEnv ? 'present' : 'missing'}</Pill>
        <Pill tone={signing.signingId ? 'ok' : 'bad'}>signing identity {signing.signingId ? 'present' : 'missing'}</Pill>
      </div>
      <p class="dim">Unsigned builds run fine for development; Gatekeeper/SmartScreen will warn on distribution until signed.</p>
    {/if}
  </Card>

  <Card title="Target matrix" desc="NativeAOT release targets — built on their native OS via CI.">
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
  table { border-collapse: collapse; width: 100%; }
  th, td { border: 1px solid var(--line); padding: 6px 10px; text-align: left; font-size: 11.5px; }
  th { background: var(--panel2); color: var(--acc); font-weight: 600; }
  .signrow { display: flex; gap: 8px; margin-bottom: 10px; flex-wrap: wrap; }
  .dim { color: var(--dim); font-size: 12px; margin-top: 8px; }
</style>
