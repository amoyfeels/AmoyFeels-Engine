<script lang="ts">
  // ConsolePanel — unified bottom dock: Build/Run Output + GameLink Console + Live Logs.
  import Pill from '../ui/Pill.svelte';
  import { api, ui } from '../state.svelte';
  import type { LogEntry, Verb } from '../api/types';

  let verbs = $state<Verb[]>([]);
  let cmd = $state('');
  let outLines = $state<string[]>([]);
  let levels = $state<Record<LogEntry['level'], boolean>>({
    debug: true,
    info: true,
    warn: true,
    error: true
  });

  $effect(() => {
    const g = ui.attached;
    if (!g) {
      verbs = [];
      return;
    }
    api.commands(g.port, g.token).then(v => (verbs = v)).catch(() => (verbs = []));
  });

  const activeRun = $derived.by(() => {
    const target = ui.outputProjectPath ?? ui.activeProjectPath;
    if (target) {
      const exact = ui.runningGames.find(r => r.path === target);
      if (exact) return exact;
    }
    return ui.runningGames[0] ?? null;
  });

  const shownLogs = $derived(ui.logs.filter(l => levels[l.level]));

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
    else if (e.key === 'ArrowUp' && outLines.length) {
      const last = [...outLines].reverse().find(l => l.startsWith('> '));
      if (last) cmd = last.slice(2);
    }
  }
</script>

<div class="con">
  <div class="subbar">
    <div class="modes">
      <button class="mode" class:on={ui.consoleTab === 'output'} onclick={() => (ui.consoleTab = 'output')}>
        Output
        {#if activeRun?.alive}<span class="dot ok"></span>{/if}
      </button>
      <button class="mode" class:on={ui.consoleTab === 'console'} onclick={() => (ui.consoleTab = 'console')}>
        Game Console
      </button>
      <button class="mode" class:on={ui.consoleTab === 'logs'} onclick={() => (ui.consoleTab = 'logs')}>
        Game Logs {#if ui.logs.length > 0}<span class="cnt">{ui.logs.length}</span>{/if}
      </button>
    </div>

    <div class="tools">
      {#if ui.consoleTab === 'output' && activeRun}
        <span class="mono dim">
          {activeRun.alive ? `pid ${activeRun.pid} · running` : `exited (${activeRun.exitCode ?? 0})`}
        </span>
      {:else if ui.consoleTab === 'console'}
        {#if verbs.length > 0}
          <span class="dim">{verbs.length} verbs</span>
        {/if}
        <button class="mini" onclick={() => (outLines = [])}>Clear</button>
      {:else if ui.consoleTab === 'logs'}
        {#each Object.keys(levels) as lvl (lvl)}
          <button
            class="chip"
            class:off={!levels[lvl as LogEntry['level']]}
            onclick={() => (levels[lvl as LogEntry['level']] = !levels[lvl as LogEntry['level']])}
          >{lvl}</button>
        {/each}
        <Pill tone={ui.logsPaused ? 'warn' : 'ok'}>{ui.logsPaused ? 'paused' : 'live'}</Pill>
        <button class="mini" onclick={() => (ui.logsPaused = !ui.logsPaused)}>{ui.logsPaused ? 'Resume' : 'Pause'}</button>
        <button class="mini" onclick={() => (ui.logs = [])}>Clear</button>
      {/if}
    </div>
  </div>

  {#if ui.consoleTab === 'output'}
    <div class="body">
      {#if activeRun}
        <pre class="term">{activeRun.logs.length
          ? activeRun.logs.join('\n')
          : (activeRun.alive ? '(running — waiting for stdout…)' : '(exited cleanly with no stdout)')}</pre>
      {:else}
        <p class="empty">No process output yet. Click <b>▶ Play</b> in the top bar to launch your active project and stream <code>dotnet run</code> logs here.</p>
      {/if}
    </div>
  {:else if ui.consoleTab === 'console'}
    <div class="body col">
      {#if !ui.attached}
        <p class="empty">No live GameLink session attached. Launch a dev build with <code>AmoyFeels.GameLink</code> to run interactive console verbs.</p>
      {:else}
        <div class="term scroll">
          {#if outLines.length === 0}
            <div class="dim">Connected to {ui.attached.name} — type <code>help</code> or any registered verb.</div>
          {/if}
          {#each outLines as line, i (i)}
            <div class="line" class:err={line.startsWith('!')}>{line}</div>
          {/each}
        </div>
        <div class="cmdrow">
          <input
            placeholder={verbs.length ? `try: ${verbs[0]?.usage ?? 'help'}` : 'help'}
            bind:value={cmd}
            onkeydown={onKey}
          />
          <button class="primary" onclick={() => void send(cmd)}>Run</button>
        </div>
      {/if}
    </div>
  {:else}
    <div class="body">
      {#if !ui.attached}
        <p class="empty">No live GameLink session attached. Streaming game logs appear here once a dev build connects.</p>
      {:else}
        <div class="term scroll">
          {#if shownLogs.length === 0}
            <div class="dim">Waiting for log entries…</div>
          {/if}
          {#each shownLogs as l (l.seq)}
            <div class="line"><span class="t">{l.t}</span> <span class="lvl {l.level}">{l.level}</span> {l.msg}</div>
          {/each}
        </div>
      {/if}
    </div>
  {/if}
</div>

<style>
  .con { display: flex; flex-direction: column; height: 100%; min-height: 0; }
  .subbar {
    display: flex; align-items: center; justify-content: space-between; gap: 8px; flex-wrap: wrap;
    padding: 4px 8px; border-bottom: 1px solid var(--line); background: var(--panel);
  }
  .modes { display: flex; gap: 4px; align-items: center; }
  .mode {
    display: inline-flex; align-items: center; gap: 5px;
    background: transparent; border: 1px solid transparent; border-radius: 6px;
    padding: 2px 9px; font-size: 11px; color: var(--dim);
  }
  .mode.on { background: var(--panel2); border-color: var(--line); color: var(--acc); }
  .dot { width: 6px; height: 6px; border-radius: 50%; display: inline-block; }
  .dot.ok { background: var(--ok); }
  .cnt {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 10px;
    padding: 0 5px; font-size: 9.5px; color: var(--dim);
  }
  .tools { display: flex; align-items: center; gap: 5px; flex-wrap: wrap; }
  .mini { padding: 2px 8px; font-size: 10.5px; border-radius: 6px; }
  .chip { padding: 1px 8px; font-size: 10.5px; border-radius: 14px; }
  .chip.off { opacity: 0.4; }

  .body { flex: 1; min-height: 0; padding: 6px 8px; overflow: auto; }
  .body.col { display: flex; flex-direction: column; gap: 6px; overflow: hidden; }
  .term {
    margin: 0; height: 100%; overflow: auto;
    background: #070d18; border: 1px solid var(--line); border-radius: var(--radius-sm);
    padding: 7px 10px; font-family: var(--mono); font-size: 11px; color: #c8d4e2;
    white-space: pre-wrap;
  }
  .term.scroll { flex: 1; min-height: 0; white-space: normal; }
  .line { padding: 1px 0; color: var(--txt); }
  .line.err { color: var(--bad); }
  .t { color: var(--dim); }
  .lvl { font-size: 9.5px; text-transform: uppercase; }
  .lvl.warn { color: var(--warn); }
  .lvl.error { color: var(--bad); }
  .lvl.info { color: var(--acc); }
  .lvl.debug { color: var(--dim); }
  .cmdrow { display: flex; gap: 6px; flex: none; }
  .cmdrow input { flex: 1; font-family: var(--mono); padding: 4px 8px; font-size: 11.5px; }
  .empty { color: var(--dim); font-size: 11.5px; padding: 8px 4px; }
  .dim { color: var(--dim); font-size: 11px; }
</style>
