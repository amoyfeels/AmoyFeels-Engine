<script lang="ts">
  import { onMount } from 'svelte';
  import Card from '../ui/Card.svelte';
  import Pill from '../ui/Pill.svelte';
  import { api, ui } from '../state.svelte';
  import type { HelpDoc } from '../api/types';

  let tokenInput = $state(ui.panelToken);
  let testResult = $state('');
  let help = $state<HelpDoc | null>(null);

  onMount(() => {
    api.help().then(h => (help = h)).catch(() => (help = null));
  });

  function saveToken(): void {
    ui.panelToken = tokenInput;
    localStorage.setItem('amoyfeels.panel.token', tokenInput);
    testResult = 'saved';
  }

  async function testConnection(): Promise<void> {
    try {
      const h = await api.health();
      testResult = `ok — version ${h.version}${ui.simulated ? ' (simulated)' : ''}`;
    } catch (e) {
      testResult = `failed: ${String(e)}`;
    }
  }

  function curl(ep: HelpDoc['endpoints'][number]): string {
    const auth = `curl -H 'Authorization: Bearer $TOKEN'`;
    if (ep.method === 'POST') return `${auth} -X POST -H 'Content-Type: application/json' -d '{"cmd":"…"}' http://127.0.0.1:5177${ep.path}`;
    if (ep.method === 'SSE') return `curl -N ${auth} 'http://127.0.0.1:5177${ep.path}'`;
    return `${auth} http://127.0.0.1:5177${ep.path}`;
  }
</script>

<div class="grid">
  <Card title="Connection" desc="Panel token — used as a Bearer header; SSE also accepts it as ?ptoken=.">
    <div class="row">
      <input type="password" placeholder="panel token" bind:value={tokenInput} />
      <button onclick={saveToken}>Save</button>
      <button class="primary" onclick={() => void testConnection()}>Test</button>
    </div>
    {#if testResult}<p class="dim">{testResult}</p>{/if}
    <p class="dim">Dev tip: launch with <code>?token=…</code> once to seed it here.</p>
  </Card>

  <Card title="Agent cheat-sheet" desc="Every endpoint, with its curl form — the panel teaches the agent API.">
    {#if help}
      {#each help.endpoints as ep (`${ep.method} ${ep.path}`)}
        <div class="ep">
          <div><Pill tone="acc">{ep.method}</Pill> <code class="path">{ep.path}</code></div>
          <div class="dim">{ep.description}</div>
          <code class="curl">{curl(ep)}</code>
        </div>
      {/each}
    {:else}
      <p class="dim">help unavailable</p>
    {/if}
  </Card>
</div>

<style>
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 16px; }
  .row { display: flex; gap: 8px; }
  .row input { flex: 1; }
  .ep { padding: 8px 0; border-bottom: 1px dashed var(--line); }
  .ep:last-child { border-bottom: none; }
  .path { color: var(--acc2); }
  .curl {
    display: block; background: var(--bg); border: 1px solid var(--line);
    border-radius: 6px; padding: 5px 8px; margin-top: 5px;
    white-space: pre-wrap; word-break: break-all; color: var(--dim);
  }
  .dim { color: var(--dim); font-size: 11.5px; margin: 6px 0; }
</style>
