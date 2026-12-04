<script lang="ts">
  // InspectorPane — the selected entity's components and fields.
  // P2: writable fields are editable. Enter or blur applies (NOT per-keystroke);
  // bool applies immediately; the two vec2 boxes apply together as one write.
  // Values ride the FieldText wire format (vec2 "x,y", invariant floats).
  import type { EntityDesc, FieldDesc, WorldData } from '../api/types';
  import { api, ui } from '../state.svelte';

  let { entity, onWorld }: { entity: EntityDesc | null; onWorld?: (w: WorldData) => void } = $props();

  // Per-field editor state, keyed `entityId.type.field` (never bleeds across entities).
  let drafts = $state<Record<string, string>>({});
  let flash = $state<Record<string, boolean>>({});
  let errors = $state<Record<string, string>>({});
  let busy = $state<Record<string, boolean>>({});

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
    if (!g || !entity || busy[k]) return; // row in flight — never double-submit
    busy[k] = true;
    errors[k] = '';
    try {
      await api.setField(g.port, g.token, entity.id, comp, f.name, value);
      drafts[k] = value; // optimistic display until the refetch lands
      flash[k] = true;
      setTimeout(() => (flash[k] = false), 700);
      if (onWorld) {
        try {
          onWorld(await api.world(g.port, g.token)); // background refetch
          delete drafts[k]; // the refetched entity carries the canonical value
        } catch {
          // refetch failed — the optimistic value stands; the poll catches up
        }
      }
    } catch (e) {
      errors[k] = e instanceof Error ? e.message : String(e);
      delete drafts[k]; // revert to the last known value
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
    else delete drafts[k]; // untouched — drop the draft, keep the known value
  }

  function onBool(comp: string, f: FieldDesc, checked: boolean): void {
    if (f.writable) void apply(comp, f, checked ? 'true' : 'false');
  }
</script>

{#if !entity}
  <p class="empty">Select an entity in the Hierarchy.</p>
{:else}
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
  .comp { padding: 6px 10px; border-bottom: 1px dashed var(--line); }
  .comp h4 {
    margin: 0 0 4px; font-size: 10.5px; color: var(--acc);
    text-transform: uppercase; letter-spacing: .5px; font-weight: 600;
  }
  .field {
    display: grid; grid-template-columns: 72px 40px 1fr;
    align-items: start; gap: 6px; padding: 2px 0; font-size: 11.5px;
  }
  .field.flash { background: color-mix(in srgb, var(--ok) 14%, transparent); }
  .fname { color: var(--dim); overflow: hidden; text-overflow: ellipsis; padding-top: 3px; }
  .kind {
    font-size: 8.5px; text-transform: uppercase; letter-spacing: .3px;
    color: var(--acc2); opacity: .8; padding-top: 4px;
  }
  .cell { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
  .cell input[type='number'], .cell input[type='text'] {
    width: 100%; font-family: var(--mono); font-size: 11px;
    padding: 2px 6px; opacity: .85;
  }
  .cell input:disabled { opacity: .45; }
  .vec2 { display: grid; grid-template-columns: 1fr 1fr; gap: 4px; }
  .ro {
    font-size: 8.5px; color: var(--dim); text-transform: uppercase;
    letter-spacing: .3px; opacity: .7;
  }
  .err { color: var(--bad); font-size: 9.5px; overflow-wrap: anywhere; }
  .empty { color: var(--dim); padding: 12px; font-size: 12px; }
</style>
