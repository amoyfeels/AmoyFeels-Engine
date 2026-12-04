<script lang="ts">
  // InspectorPane — the selected entity's components and fields.
  // P1 is READ-ONLY: the kind-aware input shapes are real (P2 just flips
  // `disabled` and wires POST /api/console-world SetField).
  import type { ComponentDesc, FieldDesc } from '../api/types';

  let { entity }: { entity: { id: number; name: string; components: ComponentDesc[] } | null } = $props();

  function vec2(v: string): [string, string] {
    const [x = '0', y = '0'] = v.split(',');
    return [x.trim(), y.trim()];
  }
</script>

{#if !entity}
  <p class="empty">Select an entity in the Hierarchy.</p>
{:else}
  <header class="head">
    <span class="name">{entity.name}</span>
    <span class="id">#{entity.id}</span>
    <span class="badge">read-only (P2)</span>
  </header>
  {#if entity.components.length === 0}
    <p class="empty">No describable components registered.</p>
  {:else}
    {#each entity.components as comp (comp.typeName)}
      <section class="comp">
        <h4>{comp.typeName}</h4>
        {#each comp.fields as f (f.name)}
          <label class="field">
            <span class="fname">{f.name}</span>
            <span class="kind">{f.kind}</span>
            {#if f.kind === 'float' || f.kind === 'int'}
              <input type="number" step={f.kind === 'int' ? 1 : 'any'} value={f.value} disabled />
            {:else if f.kind === 'bool'}
              <input type="checkbox" checked={f.value === 'true'} disabled />
            {:else if f.kind === 'vec2'}
              {@const [x, y] = vec2(f.value)}
              <span class="vec2">
                <input type="number" step="any" value={x} disabled />
                <input type="number" step="any" value={y} disabled />
              </span>
            {:else}
              <input type="text" value={f.value} disabled />
            {/if}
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
  .comp { padding: 6px 10px; border-bottom: 1px dashed var(--line); }
  .comp h4 {
    margin: 0 0 4px; font-size: 10.5px; color: var(--acc);
    text-transform: uppercase; letter-spacing: .5px; font-weight: 600;
  }
  .field {
    display: grid; grid-template-columns: 72px 40px 1fr;
    align-items: center; gap: 6px; padding: 2px 0; font-size: 11.5px;
  }
  .fname { color: var(--dim); overflow: hidden; text-overflow: ellipsis; }
  .kind {
    font-size: 8.5px; text-transform: uppercase; letter-spacing: .3px;
    color: var(--acc2); opacity: .8;
  }
  .field input[type='number'], .field input[type='text'] {
    width: 100%; font-family: var(--mono); font-size: 11px;
    padding: 2px 6px; opacity: .85;
  }
  .vec2 { display: grid; grid-template-columns: 1fr 1fr; gap: 4px; }
  .empty { color: var(--dim); padding: 12px; font-size: 12px; }
</style>
