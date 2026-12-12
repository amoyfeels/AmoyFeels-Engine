<script lang="ts">
  // Hierarchy — live ECS entity tree built from the flat /world list (parent ids).
  import { togglePlayProject, ui } from '../state.svelte';
  import type { EntityDesc } from '../api/types';

  interface Node {
    entity: EntityDesc;
    children: Node[];
    depth: number;
  }

  let collapsed = $state<Set<number>>(new Set());

  function buildTree(entities: EntityDesc[]): Node[] {
    const byParent = new Map<number, EntityDesc[]>();
    for (const e of entities) {
      const list = byParent.get(e.parent) ?? [];
      list.push(e);
      byParent.set(e.parent, list);
    }
    const walk = (parent: number, depth: number): Node[] =>
      (byParent.get(parent) ?? []).map(entity => ({
        entity,
        children: walk(entity.id, depth + 1),
        depth
      }));
    return walk(0, 0);
  }

  function flatten(nodes: Node[], out: Node[]): void {
    for (const n of nodes) {
      out.push(n);
      if (!collapsed.has(n.entity.id)) flatten(n.children, out);
    }
  }

  const rows = $derived.by(() => {
    const out: Node[] = [];
    if (ui.world) flatten(buildTree(ui.world.entities), out);
    return out;
  });

  function toggle(id: number): void {
    const next = new Set(collapsed);
    if (next.has(id)) next.delete(id);
    else next.add(id);
    collapsed = next;
  }
</script>

{#if !ui.attached}
  <div class="emptybox">
    <p class="empty">No live game attached. Launch a dev build to inspect its live ECS hierarchy.</p>
    {#if ui.activeProjectPath}
      <button class="primary" onclick={() => void togglePlayProject()}>▶ Play</button>
    {/if}
  </div>
{:else if !ui.world || ui.world.entities.length === 0}
  <p class="empty">Connected to <b>{ui.attached.name}</b> — waiting for ECS entities…</p>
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
  .tree { display: flex; flex-direction: column; overflow: auto; padding: 4px 0; }
  .row {
    display: flex; align-items: center; gap: 6px; width: 100%;
    background: none; border: none; border-radius: 0;
    padding: 3px 8px; text-align: left; font-size: 12px; color: var(--txt);
    cursor: pointer; white-space: nowrap;
  }
  .row:hover { background: var(--panel2); color: var(--txt); }
  .row.selected { background: color-mix(in srgb, var(--acc) 18%, transparent); color: var(--acc); }
  .tri { width: 12px; font-size: 9px; color: var(--dim); flex: none; }
  .tri.dim { text-align: center; }
  .name { overflow: hidden; text-overflow: ellipsis; }
  .id { margin-left: auto; color: var(--dim); font-family: var(--mono); font-size: 10px; }
  .emptybox { padding: 12px; display: flex; flex-direction: column; gap: 10px; align-items: flex-start; }
  .empty { color: var(--dim); padding: 12px; font-size: 11.5px; }
  .emptybox .empty { padding: 0; }
</style>
