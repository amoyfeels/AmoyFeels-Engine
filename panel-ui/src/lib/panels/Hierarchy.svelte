<script lang="ts">
  // Hierarchy — entity tree built from the flat /world list (parent ids).
  import { ui } from '../state.svelte';
  import type { EntityDesc, WorldData } from '../api/types';

  let { world }: { world: WorldData | null } = $props();

  interface Node {
    entity: EntityDesc;
    children: Node[];
    depth: number;
  }

  const collapsed = $state(new Set<number>());

  function buildTree(entities: EntityDesc[]): Node[] {
    const byParent = new Map<number, EntityDesc[]>();
    for (const e of entities) {
      const list = byParent.get(e.parent) ?? [];
      list.push(e);
      byParent.set(e.parent, list);
    }
    const roots: Node[] = [];
    const walk = (parent: number, depth: number): Node[] =>
      (byParent.get(parent) ?? []).map(entity => ({
        entity,
        children: walk(entity.id, depth + 1),
        depth
      }));
    roots.push(...walk(0, 0));
    return roots;
  }

  function flatten(nodes: Node[], out: Node[]): void {
    for (const n of nodes) {
      out.push(n);
      if (!collapsed.has(n.entity.id)) flatten(n.children, out);
    }
  }

  const rows = $derived.by(() => {
    const out: Node[] = [];
    if (world) flatten(buildTree(world.entities), out);
    return out;
  });

  function toggle(id: number): void {
    if (collapsed.has(id)) collapsed.delete(id);
    else collapsed.add(id);
  }
</script>

{#if !world || world.entities.length === 0}
  <p class="empty">No world data — attach a dev build.</p>
{:else}
  <div class="tree">
    {#each rows as row (row.entity.id)}
      {@const e = row.entity}
      <button
        class="row"
        class:selected={ui.selectedEntity === e.id}
        style="padding-left: {8 + row.depth * 14}px"
        onclick={() => (ui.selectedEntity = e.id)}
      >
        {#if row.children.length > 0}
          <span
            class="tri"
            onclick={ev => { ev.stopPropagation(); toggle(e.id); }}
            onkeydown={ev => { if (ev.key === 'Enter') { ev.stopPropagation(); toggle(e.id); } }}
            role="button"
            tabindex="0"
          >{collapsed.has(e.id) ? '▶' : '▼'}</span>
        {:else}
          <span class="tri dim">·</span>
        {/if}
        <span class="name">{e.name}</span>
        <span class="id">#{e.id}</span>
      </button>
    {/each}
  </div>
{/if}

<style>
  .tree { display: flex; flex-direction: column; overflow: auto; }
  .row {
    display: flex; align-items: center; gap: 6px; width: 100%;
    background: none; border: none; border-radius: 0;
    padding: 3px 8px; text-align: left; font-size: 12px; color: var(--txt);
    cursor: pointer; white-space: nowrap;
  }
  .row:hover { background: var(--panel2); }
  .row.selected { background: color-mix(in srgb, var(--acc) 18%, transparent); color: var(--acc); }
  .tri { width: 12px; font-size: 9px; color: var(--dim); flex: none; }
  .tri.dim { text-align: center; }
  .name { overflow: hidden; text-overflow: ellipsis; }
  .id { margin-left: auto; color: var(--dim); font-family: var(--mono); font-size: 10px; }
  .empty { color: var(--dim); padding: 12px; font-size: 12px; }
</style>
