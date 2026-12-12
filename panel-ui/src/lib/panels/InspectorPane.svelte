<script lang="ts">
  // InspectorPane — live editable component inspector when an entity is selected,
  // or a clean active Project / Selected Asset / SDK summary when idle.
  import Pill from '../ui/Pill.svelte';
  import type { FieldDesc } from '../api/types';
  import { api, openWorkspacePanel, ui } from '../state.svelte';

  let drafts = $state<Record<string, string>>({});
  let flash = $state<Record<string, boolean>>({});
  let errors = $state<Record<string, string>>({});
  let busy = $state<Record<string, boolean>>({});

  const entity = $derived(ui.world?.entities.find(e => e.id === ui.selectedEntity) ?? null);
  const activeProject = $derived(ui.projects.find(p => p.path === ui.activeProjectPath) ?? null);
  const editable = $derived(
    entity !== null && entity.components.some(c => c.fields.some(f => f.writable))
  );

  function key(comp: string, f: FieldDesc): string {
    return `${entity?.id ?? 0}.${comp}.${f.name}`;
  }

  function shown(comp: string, f: FieldDesc): string {
    return drafts[key(comp, f)] ?? f.value;
  }

  function vec2(v: string): [string, string] {
    const [x = '0', y = '0'] = v.split(',');
    return [x.trim(), y.trim()];
  }

  function edit(comp: string, f: FieldDesc, value: string): void {
    drafts[key(comp, f)] = value;
  }

  async function apply(comp: string, f: FieldDesc, value: string): Promise<void> {
    const g = ui.attached;
    const k = key(comp, f);
    if (!g || !entity || busy[k]) return;
    busy[k] = true;
    errors[k] = '';
    try {
      await api.setField(g.port, g.token, entity.id, comp, f.name, value);
      drafts[k] = value;
      flash[k] = true;
      setTimeout(() => (flash[k] = false), 700);
      try {
        ui.world = await api.world(g.port, g.token);
        delete drafts[k];
      } catch {
        // Poll catches up.
      }
    } catch (e) {
      errors[k] = e instanceof Error ? e.message : String(e);
      delete drafts[k];
    } finally {
      busy[k] = false;
    }
  }

  function onEditKey(ev: KeyboardEvent, comp: string, f: FieldDesc): void {
    if (ev.key === 'Enter') {
      ev.preventDefault();
      void apply(comp, f, shown(comp, f));
    }
  }

  function onBlur(comp: string, f: FieldDesc): void {
    const k = key(comp, f);
    if (drafts[k] !== undefined && drafts[k] !== f.value) void apply(comp, f, drafts[k]);
    else delete drafts[k];
  }

  function onBool(comp: string, f: FieldDesc, checked: boolean): void {
    if (f.writable) void apply(comp, f, checked ? 'true' : 'false');
  }

  function fmtBytes(n: number): string {
    if (n < 1024) return `${n} B`;
    if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
    return `${(n / (1024 * 1024)).toFixed(1)} MB`;
  }
</script>

{#if entity}
  <header class="head">
    <span class="name">{entity.name}</span>
    <span class="id">#{entity.id}</span>
    <span class="badge" class:edit={editable}>{editable ? 'live edit' : 'read-only'}</span>
  </header>
  {#if entity.components.length === 0}
    <p class="empty">No describable components registered.</p>
  {:else}
    {#each entity.components as comp (comp.typeName)}
      <section class="comp">
        <h4>{comp.typeName}</h4>
        {#each comp.fields as f (f.name)}
          {@const k = key(comp.typeName, f)}
          <label class="field" class:flash={flash[k]}>
            <span class="fname">{f.name}</span>
            <span class="kind">{f.kind}</span>
            <span class="cell">
              {#if f.kind === 'float' || f.kind === 'int'}
                <input type="number" step={f.kind === 'int' ? 1 : 'any'} value={shown(comp.typeName, f)}
                  disabled={!f.writable || busy[k]}
                  oninput={e => edit(comp.typeName, f, e.currentTarget.value)}
                  onkeydown={e => onEditKey(e, comp.typeName, f)}
                  onblur={() => onBlur(comp.typeName, f)} />
              {:else if f.kind === 'bool'}
                <input type="checkbox" checked={shown(comp.typeName, f) === 'true'}
                  disabled={!f.writable || busy[k]}
                  onchange={e => onBool(comp.typeName, f, e.currentTarget.checked)} />
              {:else if f.kind === 'vec2'}
                {@const [x, y] = vec2(shown(comp.typeName, f))}
                <span class="vec2">
                  <input type="number" step="any" value={x} disabled={!f.writable || busy[k]}
                    oninput={e => edit(comp.typeName, f, `${e.currentTarget.value},${y}`)}
                    onkeydown={e => onEditKey(e, comp.typeName, f)}
                    onblur={() => onBlur(comp.typeName, f)} />
                  <input type="number" step="any" value={y} disabled={!f.writable || busy[k]}
                    oninput={e => edit(comp.typeName, f, `${x},${e.currentTarget.value}`)}
                    onkeydown={e => onEditKey(e, comp.typeName, f)}
                    onblur={() => onBlur(comp.typeName, f)} />
                </span>
              {:else}
                <input type="text" value={shown(comp.typeName, f)} disabled={!f.writable || busy[k]}
                  oninput={e => edit(comp.typeName, f, e.currentTarget.value)}
                  onkeydown={e => onEditKey(e, comp.typeName, f)}
                  onblur={() => onBlur(comp.typeName, f)} />
              {/if}
              {#if !f.writable}<span class="ro">read-only</span>{/if}
              {#if errors[k]}<span class="err">{errors[k]}</span>{/if}
            </span>
          </label>
        {/each}
      </section>
    {/each}
  {/if}
{:else}
  <div class="idle">
    {#if ui.selectedAsset}
      <section class="comp">
        <h4>Selected Asset</h4>
        <div class="kv"><span>File</span><b class="mono ellip" title={ui.selectedAsset.name}>{ui.selectedAsset.name}</b></div>
        <div class="kv"><span>Path</span><span class="mono dim ellip" title={ui.selectedAsset.path}>{ui.selectedAsset.path}</span></div>
        <div class="kv"><span>Type</span><span class="mono">.{ui.selectedAsset.ext || 'bin'}</span></div>
        <div class="kv"><span>Size</span><span class="mono">{fmtBytes(ui.selectedAsset.size)}</span></div>
      </section>
    {/if}

    {#if activeProject}
      <section class="comp">
        <h4>Active Project</h4>
        <div class="kv"><span>Name</span><b>{activeProject.name}</b></div>
        <div class="kv"><span>SDK</span><Pill tone="acc">{activeProject.engineVersion}</Pill></div>
        <div class="kv"><span>Path</span><span class="mono dim ellip" title={activeProject.path}>{activeProject.path}</span></div>
        <div class="actrow">
          <button onclick={() => void api.openProject(activeProject.path, 'folder')}>Finder</button>
          <button onclick={() => void api.openProject(activeProject.path, 'vscode')}>VS Code</button>
          <button onclick={() => openWorkspacePanel('ship')}>⛭ Ship</button>
        </div>
      </section>
    {/if}

    {#if ui.sdk}
      <section class="comp">
        <h4>SDK Health</h4>
        <div class="kv"><span>.NET</span><Pill tone={ui.sdk.dotnetVersion ? 'ok' : 'bad'}>{ui.sdk.dotnetVersion ?? 'missing'}</Pill></div>
        <div class="kv"><span>Feed</span><Pill tone={ui.sdk.feedRegistered && ui.sdk.feedMatches ? 'ok' : 'warn'}>{ui.sdk.feedPackageCount} pkgs</Pill></div>
        <div class="kv"><span>Vulkan</span><Pill tone={ui.sdk.vulkanOk ? 'ok' : 'bad'}>{ui.sdk.vulkanOk ? 'ready' : 'error'}</Pill></div>
        <div class="kv"><span>AOT</span><Pill tone={ui.sdk.aotToolchain ? 'ok' : 'warn'}>{ui.sdk.aotToolchain ? 'ready' : 'missing'}</Pill></div>
      </section>
    {/if}

    <p class="hint">
      {ui.attached ? 'Select any node in Hierarchy (Game, Time, Renderer, Audio, or Buses) to inspect and live-edit it.' : 'When a game is running with GameLink, select any node in Hierarchy to inspect & edit it live.'}
    </p>
  </div>
{/if}

<style>
  .head {
    display: flex; align-items: center; gap: 8px;
    padding: 8px 10px; border-bottom: 1px solid var(--line);
  }
  .name { font-weight: 700; font-size: 13px; }
  .id { color: var(--dim); font-family: var(--mono); font-size: 10px; }
  .badge {
    margin-left: auto; font-size: 9.5px; color: var(--warn);
    border: 1px solid var(--warn); border-radius: 20px; padding: 1px 8px;
    text-transform: uppercase; letter-spacing: .4px;
  }
  .badge.edit { color: var(--acc); border-color: var(--acc); }
  .comp { padding: 8px 10px; border-bottom: 1px dashed var(--line); }
  .comp h4 {
    margin: 0 0 6px; font-size: 10px; color: var(--acc);
    text-transform: uppercase; letter-spacing: .6px; font-weight: 700;
  }
  .field {
    display: grid; grid-template-columns: 72px 38px 1fr;
    align-items: start; gap: 6px; padding: 2px 0; font-size: 11.5px;
  }
  .field.flash { background: color-mix(in srgb, var(--ok) 14%, transparent); }
  .fname { color: var(--dim); overflow: hidden; text-overflow: ellipsis; padding-top: 3px; }
  .kind {
    font-size: 8.5px; text-transform: uppercase; letter-spacing: .3px;
    color: var(--acc2); opacity: .85; padding-top: 4px;
  }
  .cell { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
  .cell input[type='number'], .cell input[type='text'] {
    width: 100%; font-family: var(--mono); font-size: 11px;
    padding: 2px 6px; opacity: .9;
  }
  .cell input:disabled { opacity: .45; }
  .vec2 { display: grid; grid-template-columns: 1fr 1fr; gap: 4px; }
  .ro { font-size: 8.5px; color: var(--dim); text-transform: uppercase; letter-spacing: .3px; opacity: .7; }
  .err { color: var(--bad); font-size: 9.5px; overflow-wrap: anywhere; }
  .idle { display: flex; flex-direction: column; }
  .kv {
    display: flex; justify-content: space-between; align-items: center; gap: 10px;
    padding: 3px 0; font-size: 11.5px; min-width: 0;
  }
  .kv > span:first-child { color: var(--dim); flex: none; }
  .kv .dim { color: var(--dim); }
  .ellip {
    min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
    text-align: right;
  }
  .actrow { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 8px; }
  .actrow button { padding: 3px 9px; font-size: 11px; }
  .hint { color: var(--dim); padding: 10px; font-size: 11px; line-height: 1.45; }
  .empty { color: var(--dim); padding: 12px; font-size: 12px; }
</style>
