<script lang="ts">
  import type { Snippet } from 'svelte';
  import type { DockLayoutSnapshot, DockPanel, DockRegion } from '../dock';

  let {
    panels = $bindable(),
    storageKey = 'amoyfeels.panel.dock.v1',
    center,
    content
  }: {
    panels: DockPanel[];
    storageKey?: string;
    center: Snippet;
    content: Snippet<[string]>;
  } = $props();

  const regions: DockRegion[] = ['left', 'right', 'bottom'];
  const defaults = panels.map(p => ({ ...p }));
  const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

  let leftW = $state(220);
  let rightW = $state(260);
  let bottomH = $state(220);
  let active = $state<Record<DockRegion, string>>({ left: '', right: '', bottom: '' });
  let dragId = '';

  function regionPanels(region: DockRegion): DockPanel[] {
    return panels.filter(p => p.region === region && !p.hidden);
  }

  function ensureActive(): void {
    for (const region of regions) {
      const list = regionPanels(region);
      if (!list.some(p => p.id === active[region])) active[region] = list[0]?.id ?? '';
    }
  }

  function saveLayout(): void {
    const snapshot: DockLayoutSnapshot = {
      panels: panels.map(p => ({ id: p.id, region: p.region, hidden: !!p.hidden })),
      leftW,
      rightW,
      bottomH
    };
    try {
      localStorage.setItem(storageKey, JSON.stringify(snapshot));
    } catch {
      // Storage can be unavailable in private/embedded contexts. The layout still works.
    }
  }

  function loadLayout(): void {
    try {
      const raw = localStorage.getItem(storageKey);
      if (!raw) return;
      const saved = JSON.parse(raw) as Partial<DockLayoutSnapshot>;
      if (Array.isArray(saved.panels)) {
        for (const item of saved.panels) {
          const panel = panels.find(p => p.id === item.id);
          if (!panel || !regions.includes(item.region)) continue;
          panel.region = item.region;
          panel.hidden = !!item.hidden;
        }
      }
      if (Number.isFinite(saved.leftW)) leftW = clamp(saved.leftW!, 160, 520);
      if (Number.isFinite(saved.rightW)) rightW = clamp(saved.rightW!, 160, 520);
      if (Number.isFinite(saved.bottomH)) bottomH = clamp(saved.bottomH!, 120, 520);
    } catch {
      // Corrupt or unavailable storage falls back to the declared layout.
    }
  }

  function resetLayout(): void {
    panels.splice(0, panels.length, ...defaults.map(p => ({ ...p })));
    leftW = 220;
    rightW = 260;
    bottomH = 220;
    ensureActive();
    saveLayout();
  }

  function movePanel(id: string, region: DockRegion): void {
    const panel = panels.find(p => p.id === id);
    if (!panel) return;
    panel.region = region;
    panel.hidden = false;
    active[region] = id;
    ensureActive();
    saveLayout();
  }

  function togglePanel(id: string): void {
    const panel = panels.find(p => p.id === id);
    if (!panel) return;
    panel.hidden = !panel.hidden;
    ensureActive();
    saveLayout();
  }

  function onRegionChange(id: string, ev: Event): void {
    movePanel(id, (ev.currentTarget as HTMLSelectElement).value as DockRegion);
  }

  function onDragStart(ev: DragEvent, id: string): void {
    dragId = id;
    ev.dataTransfer?.setData('text/plain', id);
    if (ev.dataTransfer) ev.dataTransfer.effectAllowed = 'move';
  }

  function onDrop(ev: DragEvent, region: DockRegion): void {
    ev.preventDefault();
    const id = ev.dataTransfer?.getData('text/plain') || dragId;
    if (id) movePanel(id, region);
    dragId = '';
  }

  function startResize(region: DockRegion, ev: MouseEvent): void {
    ev.preventDefault();
    const startX = ev.clientX;
    const startY = ev.clientY;
    const startW = region === 'left' ? leftW : rightW;
    const startH = bottomH;
    const move = (e: MouseEvent): void => {
      if (region === 'left') leftW = clamp(startW + e.clientX - startX, 160, 520);
      else if (region === 'right') rightW = clamp(startW - (e.clientX - startX), 160, 520);
      else bottomH = clamp(startH - (e.clientY - startY), 120, 520);
    };
    const up = (): void => {
      window.removeEventListener('mousemove', move);
      window.removeEventListener('mouseup', up);
      saveLayout();
    };
    window.addEventListener('mousemove', move);
    window.addEventListener('mouseup', up);
  }

  function keyResize(region: DockRegion, ev: KeyboardEvent): void {
    const step = ev.shiftKey ? 32 : 8;
    let delta = 0;
    if (region === 'bottom') {
      if (ev.key === 'ArrowUp') delta = step;
      else if (ev.key === 'ArrowDown') delta = -step;
    } else {
      const raw = ev.key === 'ArrowLeft' ? -step : ev.key === 'ArrowRight' ? step : 0;
      delta = region === 'left' ? raw : -raw;
    }
    if (!delta) return;
    ev.preventDefault();
    if (region === 'left') leftW = clamp(leftW + delta, 160, 520);
    else if (region === 'right') rightW = clamp(rightW + delta, 160, 520);
    else bottomH = clamp(bottomH + delta, 120, 520);
    saveLayout();
  }

  loadLayout();
  ensureActive();
</script>

{#snippet dockRegion(region: DockRegion)}
  {@const list = regionPanels(region)}
  <section
    class="dock-region"
    aria-label={`${region} dock`}
    ondragover={ev => ev.preventDefault()}
    ondrop={ev => onDrop(ev, region)}
  >
    <div class="dock-tabs" role="tablist" aria-label={`${region} panels`}>
      {#each list as panel (panel.id)}
        <button
          role="tab"
          class:active={active[region] === panel.id}
          aria-selected={active[region] === panel.id}
          draggable="true"
          ondragstart={ev => onDragStart(ev, panel.id)}
          onclick={() => (active[region] = panel.id)}
        >{panel.title}</button>
      {/each}
    </div>
    <div class="dock-body">
      {#each list as panel (panel.id)}
        <div class="dock-panel" hidden={active[region] !== panel.id}>
          {@render content(panel.id)}
        </div>
      {/each}
    </div>
  </section>
{/snippet}

{#snippet splitter(region: DockRegion)}
  <button
    type="button"
    class="splitter {region}"
    aria-label={`Resize ${region} dock`}
    onmousedown={ev => startResize(region, ev)}
    onkeydown={ev => keyResize(region, ev)}
  ></button>
{/snippet}

<div class="dock">
  <div class="dock-toolbar">
    <details class="panel-menu">
      <summary>Panels</summary>
      <div class="menu">
        {#each panels as panel (panel.id)}
          <div class="menu-row">
            <input
              type="checkbox"
              aria-label={`Show ${panel.title}`}
              checked={!panel.hidden}
              onchange={() => togglePanel(panel.id)}
            />
            <span>{panel.title}</span>
            <select value={panel.region} onchange={ev => onRegionChange(panel.id, ev)}>
              <option value="left">Left</option>
              <option value="right">Right</option>
              <option value="bottom">Bottom</option>
            </select>
          </div>
        {/each}
      </div>
    </details>
    <button class="reset" onclick={resetLayout}>Reset layout</button>
  </div>

  <div class="dock-main">
    {#if regionPanels('left').length > 0}
      <div class="dock-side" style="width: {leftW}px">{@render dockRegion('left')}</div>
      {@render splitter('left')}
    {/if}
    <main class="dock-center">{@render center()}</main>
    {#if regionPanels('right').length > 0}
      {@render splitter('right')}
      <div class="dock-side" style="width: {rightW}px">{@render dockRegion('right')}</div>
    {/if}
  </div>

  {#if regionPanels('bottom').length > 0}
    {@render splitter('bottom')}
    <div class="dock-bottom" style="height: {bottomH}px">{@render dockRegion('bottom')}</div>
  {/if}
</div>

<style>
  .dock {
    display: flex;
    flex-direction: column;
    height: 100%;
    min-height: 0;
    border: 1px solid var(--line);
    border-radius: var(--radius-sm);
    overflow: hidden;
    background: var(--bg);
  }
  .dock-toolbar {
    display: flex;
    justify-content: flex-end;
    align-items: center;
    gap: 6px;
    padding: 4px 6px;
    border-bottom: 1px solid var(--line);
    background: var(--panel);
  }
  .dock-toolbar button,
  .dock-toolbar summary {
    font-size: 11px;
    padding: 2px 9px;
    border: 1px solid var(--line);
    border-radius: 6px;
    background: var(--panel2);
    color: var(--dim);
    cursor: pointer;
  }
  .dock-toolbar button:hover,
  .dock-toolbar summary:hover { color: var(--acc); border-color: var(--acc); }
  .panel-menu { position: relative; }
  .panel-menu summary { list-style: none; }
  .panel-menu summary::-webkit-details-marker { display: none; }
  .menu {
    position: absolute;
    right: 0;
    top: calc(100% + 4px);
    z-index: 20;
    min-width: 230px;
    padding: 6px;
    background: var(--panel2);
    border: 1px solid var(--line);
    border-radius: 8px;
    box-shadow: 0 12px 32px rgba(0, 0, 0, 0.45);
  }
  .menu-row {
    display: grid;
    grid-template-columns: auto 1fr auto;
    align-items: center;
    gap: 8px;
    padding: 4px 6px;
    font-size: 11px;
  }
  .menu-row select {
    font-size: 10px;
    padding: 1px 4px;
  }
  .dock-main {
    display: flex;
    flex: 1;
    min-height: 0;
    min-width: 0;
  }
  .dock-center {
    flex: 1;
    min-width: 0;
    min-height: 0;
    overflow: auto;
    padding: 2px;
  }
  .dock-side {
    flex: none;
    min-width: 0;
    min-height: 0;
    display: flex;
  }
  .dock-bottom {
    flex: none;
    min-height: 0;
    display: flex;
  }
  .dock-region {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-width: 0;
    min-height: 0;
    overflow: hidden;
    background: var(--panel);
  }
  .dock-tabs {
    display: flex;
    flex: none;
    gap: 2px;
    padding: 3px 4px 0;
    border-bottom: 1px solid var(--line);
    background: var(--panel);
    overflow-x: auto;
  }
  .dock-tabs button {
    border: 1px solid transparent;
    border-bottom: none;
    border-radius: 6px 6px 0 0;
    padding: 3px 10px;
    background: transparent;
    color: var(--dim);
    font-size: 10.5px;
    white-space: nowrap;
  }
  .dock-tabs button.active {
    color: var(--acc);
    background: var(--panel2);
    border-color: var(--line);
  }
  .dock-body {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }
  .dock-panel {
    min-height: 100%;
  }
  .splitter {
    flex: none;
    background: transparent;
    border: none;
    padding: 0;
    z-index: 2;
  }
  .splitter.left,
  .splitter.right {
    width: 6px;
    cursor: col-resize;
  }
  .splitter.bottom {
    height: 6px;
    cursor: row-resize;
  }
  .splitter:hover,
  .splitter:focus-visible {
    background: color-mix(in srgb, var(--acc) 30%, transparent);
    outline: none;
  }
  @media (max-width: 900px) {
    .dock-main { flex-direction: column; }
    .dock-side { width: 100% !important; max-height: 240px; }
    .dock-bottom { height: 200px !important; }
    .splitter { display: none; }
  }
</style>
