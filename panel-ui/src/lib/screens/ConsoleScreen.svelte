<script lang="ts">
  import Card from '../ui/Card.svelte';
  import { api, ui } from '../state.svelte';
  import type { LogEntry, Verb } from '../api/types';

  let verbs = $state<Verb[]>([]);
  let outLines = $state<string[]>([]);
  let logs = $state<LogEntry[]>([]);
  let cmd = $state('');
  let copied = $state(false);

  $effect(() => {
    const g = ui.attached;
    if (!g) return;
    api.commands(g.port, g.token).then(v => (verbs = v)).catch(() => (verbs = []));
    return api.streamLogs(g.port, g.token, 0, entries => {
      logs = [...logs, ...entries].slice(-400);
    });
  });

  async function send(c: string): Promise<void> {
    const g = ui.attached;
    if (!g || !c.trim()) return;
    outLines = [...outLines, `> ${c}`];
    cmd = '';
    try {
      const r = await api.console(g.port, g.token, c);
      outLines = [...outLines, ...(r.ok ? r.output.split('\n') : [`! ${r.output}`])];
    } catch (e) {
      outLines = [...outLines, `! ${String(e)}`];
    }
  }

  function onKey(e: KeyboardEvent): void {
    if (e.key === 'Enter') void send(cmd);
  }

  function copyAll(): void {
    const text = [...outLines, ...logs.map(l => `${l.t} [${l.level}] ${l.msg}`)].join('\n');
    void navigator.clipboard.writeText(text).then(() => {
      copied = true;
      setTimeout(() => (copied = false), 1500);
    });
  }
</script>

{#if !ui.attached}
  <Card title="No game attached" desc="Attach a dev build from the Dashboard first.">
    <button class="primary" onclick={() => (ui.screen = 'dashboard')}>Go to Dashboard</button>
  </Card>
{:else}
  <div class="wrap">
    <Card title="Terminal" desc="Command output and the game's log stream, merged.">
      <div class="term">
        {#each outLines as line, i (i)}<div class="line" class:err={line.startsWith('!')}>{line}</div>{/each}
        {#each logs as l (l.seq)}
          <div class="line"><span class="t">{l.t}</span> <span class="lvl {l.level}">{l.level}</span> {l.msg}</div>
        {/each}
      </div>
      <div class="cmdrow">
        <input placeholder="type a command — see the palette →" bind:value={cmd} onkeydown={onKey} />
        <button class="primary" onclick={() => send(cmd)}>Run</button>
        <button onclick={copyAll}>{copied ? 'Copied ✓' : 'Copy all'}</button>
      </div>
    </Card>

    <Card title="Command palette" desc="From the game's verb registry (GET /api/commands) — click to insert.">
      {#each verbs as v (v.name)}
        <button class="verb" onclick={() => (cmd = v.usage.replace(/<[^>]+>/g, ''))}>
          <code>{v.usage}</code> <span class="dim">— {v.help}</span>
        </button>
      {/each}
      {#if verbs.length === 0}<p class="dim">no verbs reported</p>{/if}
    </Card>
  </div>
{/if}

<style>
  .wrap { display: grid; grid-template-columns: minmax(420px, 2fr) minmax(260px, 1fr); gap: 16px; }
  .term {
    background: var(--bg); border: 1px solid var(--line); border-radius: var(--radius-sm);
    padding: 10px 12px; min-height: 320px; max-height: 520px; overflow: auto;
    font-family: var(--mono); font-size: 11.5px;
  }
  .line { padding: 1px 0; }
  .line.err { color: var(--bad); }
  .t { color: var(--dim); }
  .lvl { font-size: 10px; text-transform: uppercase; }
  .lvl.warn { color: var(--warn); }
  .lvl.error { color: var(--bad); }
  .lvl.info { color: var(--acc); }
  .lvl.debug { color: var(--dim); }
  .cmdrow { display: flex; gap: 8px; margin-top: 10px; }
  .cmdrow input { flex: 1; font-family: var(--mono); }
  .verb { display: block; width: 100%; text-align: left; margin: 4px 0; padding: 6px 10px; }
  .dim { color: var(--dim); }
</style>
