<script lang="ts">
  // PlayControls — pause / resume / step / timescale over the game's console verbs.
  import { api, ui } from '../state.svelte';

  let { frame }: { frame: number } = $props();

  let paused = $state(false);
  let timescale = $state(1);
  let lastFrame = -1;

  async function send(cmd: string): Promise<void> {
    const g = ui.attached;
    if (!g) return;
    try {
      const r = await api.console(g.port, g.token, cmd);
      const m = /time:\s*(paused|running).*?scale\s*=\s*([0-9.]+)/.exec(r.output);
      if (m) {
        paused = m[1] === 'paused';
        timescale = Number(m[2]);
      } else if (cmd.startsWith('pause')) paused = true;
      else if (cmd.startsWith('resume')) paused = false;
    } catch {
      // game went away — the shell's Live pill covers it
    }
  }

  $effect(() => {
    const g = ui.attached;
    if (!g) return;
    void send('time'); // sync once on attach
    const id = setInterval(() => {
      if (lastFrame >= 0 && frame === lastFrame) paused = true;
      else if (lastFrame >= 0 && frame !== lastFrame) paused = false;
      lastFrame = frame;
    }, 500);
    return () => clearInterval(id);
  });

  function onScale(ev: Event): void {
    timescale = Number((ev.currentTarget as HTMLSelectElement).value);
    void send(`timescale ${timescale}`);
  }
</script>

<div class="play">
  <button class="pbtn" onclick={() => send(paused ? 'resume' : 'pause')} title={paused ? 'Resume gameplay' : 'Pause gameplay'}>
    {paused ? '▶' : '⏸'}
  </button>
  <button class="pbtn" onclick={() => send('step 1')} title="Advance exactly one fixed update (while paused)">⏭</button>
  <select value={timescale} onchange={onScale} aria-label="Timescale">
    <option value={0.25}>0.25×</option>
    <option value={0.5}>0.5×</option>
    <option value={1}>1×</option>
    <option value={2}>2×</option>
  </select>
  <span class="state" class:paused>
    {paused ? '⏸ paused' : '● playing'}
    <span class="scale">{timescale}×</span>
  </span>
</div>

<style>
  .play { display: flex; align-items: center; gap: 6px; }
  .pbtn {
    width: 28px; height: 24px; padding: 0;
    font-size: 12px; line-height: 1;
    background: var(--panel2); border: 1px solid var(--line); border-radius: 6px;
    color: var(--acc); cursor: pointer;
  }
  .pbtn:hover { border-color: var(--acc); }
  select {
    background: var(--panel2); border: 1px solid var(--line); border-radius: 6px;
    color: var(--txt); font-size: 11px; padding: 2px 4px;
  }
  .state { font-size: 11px; color: var(--ok); white-space: nowrap; }
  .state.paused { color: var(--warn); }
  .scale { color: var(--dim); margin-left: 4px; }
</style>
