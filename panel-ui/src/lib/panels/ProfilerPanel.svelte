<script lang="ts">
  // ProfilerPanel — live FPS/frame-time sparklines, renderer/ECS stats, and audio mixer.
  import Card from '../ui/Card.svelte';
  import Tile from '../ui/Tile.svelte';
  import Spark from '../ui/Spark.svelte';
  import { api, togglePlayProject, ui } from '../state.svelte';

  let gains = $state({ master: 0.8, music: 1, sfx: 1, ui: 1 });
  let msg = $state('');

  async function sendVerb(cmd: string): Promise<void> {
    const g = ui.attached;
    if (!g) return;
    try {
      const r = await api.console(g.port, g.token, cmd);
      msg = r.ok ? r.output : `! ${r.output}`;
    } catch (e) {
      msg = `! ${String(e)}`;
    }
  }

  function onVolume(bus: keyof typeof gains): void {
    void sendVerb(`volume ${bus} ${gains[bus].toFixed(2)}`);
  }
</script>

<div class="wrap">
  {#if !ui.attached}
    <Card title="Profiler & Mixer" desc="Live FPS, frame time, draw calls, ECS counters, and audio bus levels.">
      <p class="dim">No live GameLink session attached yet.</p>
      {#if ui.activeProjectPath}
        <button class="primary mt" onclick={() => void togglePlayProject()}>▶ Play Active Project</button>
      {/if}
    </Card>
  {:else}
    <div class="grid">
      <div class="tiles">
        <Tile label="FPS" value={ui.stats ? ui.stats.fps.toFixed(1) : '—'} tone="accent" />
        <Tile label="Frame" value={ui.stats ? ui.stats.frameMs.toFixed(1) : '—'} unit="ms" tone="accent" />
        <Tile label="Memory" value={ui.stats ? (ui.stats.memory.managedBytes / 1e6).toFixed(0) : '—'} unit="MB" />
        <Tile label="Frame #" value={ui.stats ? String(ui.stats.game.frame) : '—'} />
      </div>

      <Card title="Frame History" desc="Live FPS and frame time over SSE.">
        <div class="sparks">
          <div><span class="cap">fps</span><Spark values={ui.fpsHist} color="#38d0c4" /></div>
          <div><span class="cap">frame ms</span><Spark values={ui.msHist} color="#7c9cff" /></div>
        </div>
      </Card>

      <Card title="Renderer & World" desc="RendererStats + ECS/physics counters.">
        {#if ui.stats}
          <div class="tiles">
            <Tile label="Draw calls" value={String(ui.stats.renderer.drawCalls)} />
            <Tile label="Batches" value={String(ui.stats.renderer.batches)} />
            <Tile label="Sprites" value={String(ui.stats.renderer.sprites)} />
            <Tile label="Tex binds" value={String(ui.stats.renderer.textureBinds)} />
            <Tile label="Entities" value={String(ui.stats.world.entities)} />
            <Tile label="Bodies" value={String(ui.stats.world.bodies)} />
            <Tile label="Particles" value={String(ui.stats.world.particles)} />
            <Tile label="Vertices" value={String(ui.stats.renderer.vertices)} />
          </div>
        {:else}
          <p class="dim">Waiting for first snapshot…</p>
        {/if}
      </Card>

      <Card title="Audio Mixer & Quick Verbs" desc="Drives the same console verbs available to the in-game console and AI agents.">
        {#each Object.keys(gains) as bus (bus)}
          <label class="mix">
            <span>{bus}</span>
            <input
              type="range" min="0" max="1" step="0.05"
              bind:value={gains[bus as keyof typeof gains]}
              onchange={() => onVolume(bus as keyof typeof gains)}
            />
            <span class="mono">{gains[bus as keyof typeof gains].toFixed(2)}</span>
          </label>
        {/each}
        <div class="quick">
          <button onclick={() => void sendVerb('music calm')}>music calm</button>
          <button onclick={() => void sendVerb('music upbeat')}>music upbeat</button>
          <button onclick={() => void sendVerb('music off')}>music off</button>
          <button onclick={() => void sendVerb('fx palette 2')}>fx palette</button>
          <button onclick={() => void sendVerb('fx flash')}>fx flash</button>
          <button onclick={() => void sendVerb('transition wipeleft')}>transition</button>
        </div>
        {#if msg}<p class="mono msg">{msg}</p>{/if}
      </Card>
    </div>
  {/if}
</div>

<style>
  .wrap { padding: 12px; }
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(310px, 1fr)); gap: 12px; }
  .tiles {
    grid-column: 1 / -1; display: grid;
    grid-template-columns: repeat(auto-fit, minmax(115px, 1fr)); gap: 8px;
  }
  .sparks { display: flex; flex-wrap: wrap; gap: 18px; }
  .cap { color: var(--dim); font-size: 10px; text-transform: uppercase; letter-spacing: .6px; display: block; margin-bottom: 4px; }
  .mix { display: flex; align-items: center; gap: 10px; padding: 3px 0; }
  .mix span:first-child { width: 54px; color: var(--dim); text-transform: capitalize; }
  .mix input { flex: 1; }
  .quick { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 10px; }
  .msg { color: var(--dim); margin-top: 8px; }
  .dim { color: var(--dim); font-size: 12px; }
  .mt { margin-top: 10px; }
</style>
