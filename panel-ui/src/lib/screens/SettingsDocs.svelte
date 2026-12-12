<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api, ui } from '../state.svelte';
  import type { HelpDoc } from '../api/types';

  let tokenInput = $state(ui.panelToken);
  let testResult = $state('');
  let copied = $state(false);
  let help = $state<HelpDoc | null>(null);
  let apiOrigin = $state('');

  onMount(() => {
    apiOrigin = window.location.origin;
    api.help().then(h => (help = h)).catch(() => (help = null));
  });

  function saveToken(): void {
    ui.panelToken = tokenInput;
    localStorage.setItem('amoyfeels.panel.token', tokenInput);
    testResult = 'Token saved.';
  }

  async function copyToken(): Promise<void> {
    if (!ui.panelToken) return;
    try {
      await navigator.clipboard.writeText(ui.panelToken);
      copied = true;
      setTimeout(() => (copied = false), 1800);
    } catch {
      testResult = 'Could not access clipboard.';
    }
  }

  async function testConnection(): Promise<void> {
    try {
      const h = await api.health();
      testResult = `Connected — Hub API v${h.version}${ui.simulated ? ' (simulated)' : ''}`;
    } catch (e) {
      testResult = `Failed: ${String(e)}`;
    }
  }

  function curl(ep: HelpDoc['endpoints'][number]): string {
    const base = apiOrigin || 'http://localhost:5177';
    const auth = `curl -H 'Authorization: Bearer $TOKEN'`;
    if (ep.method === 'POST') return `${auth} -X POST -H 'Content-Type: application/json' -d '{}' ${base}${ep.path}`;
    if (ep.method === 'SSE') return `curl -N ${auth} '${base}${ep.path}'`;
    return `${auth} ${base}${ep.path}`;
  }
</script>

<div class="layout">
  <Card
    title="AI Agent & Local API Access"
    desc="AmoyFeels Hub exposes a local REST API so AI coding agents (Claude, Codex, Cursor, Gemini CLI) can inspect your running game, capture screenshots, or trigger builds."
  >
    <div class="statusrow">
      <div class="statusleft">
        <Pill tone={ui.simulated ? 'warn' : 'ok'}>
          {ui.simulated ? 'Simulated mode (no Hub server)' : 'Auto-connected ✓'}
        </Pill>
        {#if apiOrigin}<code class="dim">{apiOrigin}</code>{/if}
      </div>
      <div class="statusactions">
        <button class="primary" onclick={() => void copyToken()} disabled={!ui.panelToken}>
          {copied ? 'Copied ✓' : 'Copy Agent Token'}
        </button>
        <button onclick={() => void testConnection()}>Test API</button>
      </div>
    </div>

    {#if testResult}<p class="msg">{testResult}</p>{/if}

    <details class="manual">
      <summary>Manual token override (only needed when opening in an external browser)</summary>
      <div class="row">
        <input type="password" placeholder="panel token" bind:value={tokenInput} />
        <button onclick={saveToken}>Save</button>
      </div>
    </details>
  </Card>

  <Card title="Agent API Reference" desc="Every Hub endpoint with ready-to-run curl commands for AI agents or scripts.">
    {#if help}
      {#each help.endpoints as ep (`${ep.method} ${ep.path}`)}
        <div class="ep">
          <div><Pill tone="acc">{ep.method}</Pill> <code class="path">{ep.path}</code></div>
          <div class="dim">{ep.description}</div>
          <code class="curl">{curl(ep)}</code>
        </div>
      {/each}
    {:else}
      <p class="dim">API reference unavailable.</p>
    {/if}
  </Card>
</div>

<style>
  .layout { display: flex; flex-direction: column; gap: 14px; padding: 14px; max-width: 980px; }
  .statusrow { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; }
  .statusleft, .statusactions { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .msg { color: var(--ok); font-size: 12px; margin-top: 8px; }
  .manual { margin-top: 12px; border-top: 1px dashed var(--line); padding-top: 10px; }
  .manual summary { cursor: pointer; font-size: 11.5px; color: var(--dim); }
  .row { display: flex; gap: 8px; margin-top: 8px; }
  .row input { flex: 1; }
  .ep { padding: 8px 0; border-bottom: 1px dashed var(--line); }
  .ep:last-child { border-bottom: none; }
  .path { color: var(--acc2); }
  .curl {
    display: block; background: var(--bg); border: 1px solid var(--line);
    border-radius: 6px; padding: 5px 8px; margin-top: 5px;
    white-space: pre-wrap; word-break: break-all; color: var(--dim);
  }
  .dim { color: var(--dim); font-size: 11.5px; margin: 4px 0; }
</style>
