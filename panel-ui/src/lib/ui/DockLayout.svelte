<script lang="ts">
  import type { Snippet } from 'svelte';
  import type { DockLayoutSnapshot, DockPanel, DockPresetId, DockRegion } from '../dock';

  let {
    panels = $bindable(),
    storageKey = 'amoyfeels.hub.dock.v2',
    content
  }: {
    panels: DockPanel[];
    storageKey?: string;
    content: Snippet<[string]>;
  } = $props();

  const allRegions: DockRegion[] = ['left', 'center', 'right', 'bottom'];
  const defaults = panels.map(p => ({ ...p }));
  const DEFAULT_LEFT = 240;
  const DEFAULT_RIGHT = 285;
  const DEFAULT_BOTTOM = 210;
  const clamp = (v: number, lo: number, hi: number): number => Math.min(hi, Math.max(lo, v));

  let leftW = $state(DEFAULT_LEFT);
  let rightW = $state(DEFAULT_RIGHT);
  let bottomH = $state(DEFAULT_BOTTOM);
  let active = $state<Record<DockRegion, string>>({ left: '', center: '', right: '', bottom: '' });

  // Drag-and-drop visual state
  let draggingId = $state<string | null>(null);
  let hoverRegion = $state<DockRegion | null>(null);
  let hoverTabId = $state<string | null>(null);

  // Smooth pointer-capture resize state
  let resizing = $state<'left' | 'right' | 'bottom' | null>(null);

  function regionPanels(region: DockRegion): DockPanel[] {
    return panels.filter(p => p.region === region && !p.hidden);
  }

  function ensureActive(): void {
    for (const region of allRegions) {
      const list = regionPanels(region);
      if (!list.some(p => p.id === active[region])) {
        active[region] = list[0]?.id ?? '';
      }
    }
  }

  function saveLayout(): void {
    const snapshot: DockLayoutSnapshot = {
      version: 2,
      panels: panels.map(p => ({ id: p.id, region: p.region, hidden: !!p.hidden })),
      active: { ...active },
      leftW,
      rightW,
      bottomH
    };
    try {
      localStorage.setItem(storageKey, JSON.stringify(snapshot));
    } catch {
      // Storage unavailable in restricted contexts — layout still works in-memory.
    }
  }

  function loadLayout(): void {
    try {
      const raw = localStorage.getItem(storageKey);
      if (!raw) return;
      const saved = JSON.parse(raw) as Partial<DockLayoutSnapshot>;
      if (saved.version !== 2) return;
      if (Array.isArray(saved.panels)) {
        // Reorder and restore region/hidden flags while preserving any newly added default panels.
        const byId = new Map(panels.map(p => [p.id, p]));
        const next: DockPanel[] = [];
        for (const item of saved.panels) {
          const panel = byId.get(item.id);
          if (!panel || !allRegions.includes(item.region)) continue;
          panel.region = item.region;
          panel.hidden = !!item.hidden;
          next.push(panel);
          byId.delete(item.id);
        }
        for (const leftover of byId.values()) next.push(leftover);
        panels.splice(0, panels.length, ...next);
      }
      if (saved.active) {
        for (const r of allRegions) {
          const a = saved.active[r];
          if (typeof a === 'string') active[r] = a;
        }
      }
      if (Number.isFinite(saved.leftW)) leftW = clamp(saved.leftW!, 170, 560);
      if (Number.isFinite(saved.rightW)) rightW = clamp(saved.rightW!, 190, 560);
      if (Number.isFinite(saved.bottomH)) bottomH = clamp(saved.bottomH!, 120, 520);
    } catch {
      // Fall back to defaults on corrupt storage.
    }
  }

  export function openPanel(id: string): void {
    const panel = panels.find(p => p.id === id);
    if (!panel) return;
    panel.hidden = false;
    active[panel.region] = panel.id;
    ensureActive();
    saveLayout();
  }

  export function closePanel(id: string): void {
    const panel = panels.find(p => p.id === id);
    if (!panel) return;
    panel.hidden = true;
    ensureActive();
    saveLayout();
  }

  export function togglePanel(id: string): void {
    const panel = panels.find(p => p.id === id);
    if (!panel) return;
    if (panel.hidden) {
      panel.hidden = false;
      active[panel.region] = panel.id;
    } else {
      panel.hidden = true;
    }
    ensureActive();
    saveLayout();
  }

  export function movePanel(id: string, region: DockRegion, beforeId?: string): void {
    const idx = panels.findIndex(p => p.id === id);
    if (idx < 0) return;
    const [panel] = panels.splice(idx, 1);
    if (!panel) return;
    panel.region = region;
    panel.hidden = false;
    if (beforeId && beforeId !== id) {
      const targetIdx = panels.findIndex(p => p.id === beforeId);
      if (targetIdx >= 0) panels.splice(targetIdx, 0, panel);
      else panels.push(panel);
    } else {
      panels.push(panel);
    }
    active[region] = panel.id;
    ensureActive();
    saveLayout();
  }

  export function resetLayout(): void {
    panels.splice(0, panels.length, ...defaults.map(p => ({ ...p })));
    leftW = DEFAULT_LEFT;
    rightW = DEFAULT_RIGHT;
    bottomH = DEFAULT_BOTTOM;
    active.left = 'files';
    active.center = 'projects';
    active.right = 'inspector';
    active.bottom = 'console';
    ensureActive();
    saveLayout();
  }

  export function applyPreset(preset: DockPresetId): void {
    if (preset === 'studio') {
      resetLayout();
      return;
    }
    panels.splice(0, panels.length, ...defaults.map(p => ({ ...p })));
    if (preset === 'play') {
      const visible = new Set(['game', 'profiler', 'hierarchy', 'inspector', 'console']);
      for (const p of panels) p.hidden = !visible.has(p.id);
      leftW = 220;
      rightW = 285;
      bottomH = 190;
      active.left = 'hierarchy';
      active.center = 'game';
      active.right = 'inspector';
      active.bottom = 'console';
    } else if (preset === 'minimal') {
      for (const p of panels) p.hidden = p.id !== 'projects';
      active.center = 'projects';
    }
    ensureActive();
    saveLayout();
  }

  function onDragStart(ev: DragEvent, id: string): void {
    draggingId = id;
    ev.dataTransfer?.setData('text/plain', id);
    if (ev.dataTransfer) ev.dataTransfer.effectAllowed = 'move';
  }

  function onDragEnd(): void {
    draggingId = null;
    hoverRegion = null;
    hoverTabId = null;
  }

  function onRegionDragOver(ev: DragEvent, region: DockRegion): void {
    if (!draggingId) return;
    ev.preventDefault();
    if (ev.dataTransfer) ev.dataTransfer.dropEffect = 'move';
    hoverRegion = region;
  }

  function onRegionDrop(ev: DragEvent, region: DockRegion): void {
    ev.preventDefault();
    const id = ev.dataTransfer?.getData('text/plain') || draggingId;
    if (id) movePanel(id, region, hoverTabId ?? undefined);
    onDragEnd();
  }

  function onTabDragOver(ev: DragEvent, region: DockRegion, tabId: string): void {
    if (!draggingId) return;
    ev.preventDefault();
    ev.stopPropagation();
    hoverRegion = region;
    hoverTabId = tabId;
  }

  function onTabDrop(ev: DragEvent, region: DockRegion, tabId: string): void {
    ev.preventDefault();
    ev.stopPropagation();
    const id = ev.dataTransfer?.getData('text/plain') || draggingId;
    if (id) movePanel(id, region, tabId);
    onDragEnd();
  }

  function startResize(region: 'left' | 'right' | 'bottom', ev: PointerEvent): void {
    ev.preventDefault();
    const target = ev.currentTarget as HTMLElement;
    target.setPointerCapture(ev.pointerId);
    resizing = region;
    const startX = ev.clientX;
    const startY = ev.clientY;
    const startW = region === 'left' ? leftW : rightW;
    const startH = bottomH;

    const move = (e: PointerEvent): void => {
      if (region === 'left') leftW = clamp(startW + (e.clientX - startX), 170, 560);
      else if (region === 'right') rightW = clamp(startW - (e.clientX - startX), 190, 560);
      else bottomH = clamp(startH - (e.clientY - startY), 120, 520);
    };
    const up = (e: PointerEvent): void => {
      try { target.releasePointerCapture(e.pointerId); } catch { /* ignore */ }
      target.removeEventListener('pointermove', move);
      target.removeEventListener('pointerup', up);
      target.removeEventListener('pointercancel', up);
      resizing = null;
      target.blur();
      saveLayout();
    };
    target.addEventListener('pointermove', move);
    target.addEventListener('pointerup', up);
    target.addEventListener('pointercancel', up);
  }

  function resetRegionSize(region: 'left' | 'right' | 'bottom'): void {
    if (region === 'left') leftW = DEFAULT_LEFT;
    else if (region === 'right') rightW = DEFAULT_RIGHT;
    else bottomH = DEFAULT_BOTTOM;
    saveLayout();
  }

  function keyResize(region: 'left' | 'right' | 'bottom', ev: KeyboardEvent): void {
    const step = ev.shiftKey ? 32 : 10;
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
    if (region === 'left') leftW = clamp(leftW + delta, 170, 560);
    else if (region === 'right') rightW = clamp(rightW + delta, 190, 560);
    else bottomH = clamp(bottomH + delta, 120, 520);
    saveLayout();
  }

  const leftList = $derived(regionPanels('left'));
  const centerList = $derived(regionPanels('center'));
  const rightList = $derived(regionPanels('right'));
  const bottomList = $derived(regionPanels('bottom'));
  const anyVisible = $derived(
    leftList.length + centerList.length + rightList.length + bottomList.length > 0
  );

  loadLayout();
  ensureActive();
</script>

{#snippet dockRegion(region: DockRegion, list: DockPanel[])}
  <section
    class="dock-region"
    class:drop-over={draggingId !== null && hoverRegion === region}
    aria-label={`${region} dock`}
    ondragover={ev => onRegionDragOver(ev, region)}
    ondrop={ev => onRegionDrop(ev, region)}
  >
    <div class="dock-tabs" role="tablist" aria-label={`${region} panels`}>
      {#each list as panel (panel.id)}
        {@const isActive = active[region] === panel.id}
        <div
          class="tab"
          class:active={isActive}
          class:dragging={draggingId === panel.id}
          class:insert-before={draggingId !== null && draggingId !== panel.id && hoverTabId === panel.id}
          role="tab"
          tabindex={isActive ? 0 : -1}
          aria-selected={isActive}
          draggable="true"
          ondragstart={ev => onDragStart(ev, panel.id)}
          ondragend={onDragEnd}
          ondragover={ev => onTabDragOver(ev, region, panel.id)}
          ondrop={ev => onTabDrop(ev, region, panel.id)}
          onclick={() => { active[region] = panel.id; saveLayout(); }}
          onauxclick={ev => { if (ev.button === 1) { ev.preventDefault(); closePanel(panel.id); } }}
          onkeydown={ev => { if (ev.key === 'Enter' || ev.key === ' ') { ev.preventDefault(); active[region] = panel.id; saveLayout(); } }}
        >
          {#if panel.icon}<span class="ticon">{panel.icon}</span>{/if}
          <span class="tlabel">{panel.title}</span>
          <button
            type="button"
            class="tclose"
            title={`Close ${panel.title}`}
            aria-label={`Close ${panel.title}`}
            onclick={ev => { ev.stopPropagation(); closePanel(panel.id); }}
          >×</button>
        </div>
      {/each}
    </div>

    <div class="dock-body">
      {#each list as panel (panel.id)}
        <div class="dock-panel" hidden={active[region] !== panel.id}>
          {@render content(panel.id)}
        </div>
      {/each}
    </div>

    {#if draggingId && hoverRegion === region}
      <div class="drop-scrim">Snap to {region}</div>
    {/if}
  </section>
{/snippet}

{#snippet splitter(region: 'left' | 'right' | 'bottom')}
  <button
    type="button"
    class="splitter {region}"
    class:active={resizing === region}
    aria-label={`Resize ${region} dock`}
    title="Drag to resize · Double-click to reset"
    onpointerdown={ev => startResize(region, ev)}
    ondblclick={() => resetRegionSize(region)}
    onkeydown={ev => keyResize(region, ev)}
  ></button>
{/snippet}

<div class="dock" class:resizing={resizing !== null}>
  <div class="dock-main">
    {#if leftList.length > 0}
      <div class="dock-side" style="width: {leftW}px">
        {@render dockRegion('left', leftList)}
      </div>
      {@render splitter('left')}
    {/if}

    <main
      class="dock-center"
      ondragover={ev => onRegionDragOver(ev, 'center')}
      ondrop={ev => onRegionDrop(ev, 'center')}
    >
      {#if centerList.length > 0}
        {@render dockRegion('center', centerList)}
      {:else if !anyVisible}
        <div class="empty-stage">
          <div class="empty-card">
            <h3>Workspace is empty</h3>
            <p>Open any window from the <b>Window ▾</b> menu above, or restore the default studio layout.</p>
            <button class="primary" onclick={resetLayout}>Reset Studio Layout</button>
          </div>
        </div>
      {:else}
        <div class="empty-stage" class:drop-over={draggingId !== null && hoverRegion === 'center'}>
          <div class="empty-card subtle">
            <p>Drag any panel tab here to dock in center, or open a window from <b>Window ▾</b>.</p>
          </div>
        </div>
      {/if}
    </main>

    {#if rightList.length > 0}
      {@render splitter('right')}
      <div class="dock-side" style="width: {rightW}px">
        {@render dockRegion('right', rightList)}
      </div>
    {/if}
  </div>

  {#if bottomList.length > 0}
    {@render splitter('bottom')}
    <div class="dock-bottom" style="height: {bottomH}px">
      {@render dockRegion('bottom', bottomList)}
    </div>
  {/if}

  <!-- Edge snap zones appear smoothly while dragging a tab onto a collapsed region -->
  {#if draggingId}
    {#if leftList.length === 0}
      <div
        class="edge-zone left"
        class:over={hoverRegion === 'left'}
        role="region"
        aria-label="Snap to left dock"
        ondragover={ev => onRegionDragOver(ev, 'left')}
        ondrop={ev => onRegionDrop(ev, 'left')}
      ><span>Snap Left</span></div>
    {/if}
    {#if rightList.length === 0}
      <div
        class="edge-zone right"
        class:over={hoverRegion === 'right'}
        role="region"
        aria-label="Snap to right dock"
        ondragover={ev => onRegionDragOver(ev, 'right')}
        ondrop={ev => onRegionDrop(ev, 'right')}
      ><span>Snap Right</span></div>
    {/if}
    {#if bottomList.length === 0}
      <div
        class="edge-zone bottom"
        class:over={hoverRegion === 'bottom'}
        role="region"
        aria-label="Snap to bottom dock"
        ondragover={ev => onRegionDragOver(ev, 'bottom')}
        ondrop={ev => onRegionDrop(ev, 'bottom')}
      ><span>Snap Bottom</span></div>
    {/if}
  {/if}
</div>

<style>
  .dock {
    position: relative;
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
    min-width: 0;
    overflow: hidden;
    background: var(--bg);
  }
  .dock.resizing {
    user-select: none;
    -webkit-user-select: none;
  }
  .dock.resizing .dock-body {
    pointer-events: none;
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
    display: flex;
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
    position: relative;
    display: flex;
    flex: 1;
    flex-direction: column;
    min-width: 0;
    min-height: 0;
    overflow: hidden;
    background: var(--surface);
  }
  .dock-region.drop-over {
    outline: 2px solid var(--acc);
    outline-offset: -2px;
  }

  .dock-tabs {
    display: flex;
    flex: none;
    align-items: flex-end;
    gap: 2px;
    padding: 4px 6px 0;
    background: var(--panel);
    border-bottom: 1px solid var(--line);
    overflow-x: auto;
    scrollbar-width: none;
  }
  .dock-tabs::-webkit-scrollbar { display: none; }

  .tab {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 5px 8px 5px 10px;
    border: 1px solid transparent;
    border-bottom: none;
    border-radius: 7px 7px 0 0;
    background: transparent;
    color: var(--dim);
    font-size: 11.5px;
    font-weight: 500;
    white-space: nowrap;
    cursor: grab;
    user-select: none;
    -webkit-user-select: none;
    transition: background 0.12s ease, color 0.12s ease, border-color 0.12s ease;
  }
  .tab:hover {
    color: var(--txt);
    background: color-mix(in srgb, var(--panel2) 55%, transparent);
  }
  .tab.active {
    color: var(--acc);
    background: var(--surface);
    border-color: var(--line);
    position: relative;
  }
  .tab.active::after {
    content: '';
    position: absolute;
    left: 0;
    right: 0;
    bottom: -1px;
    height: 1px;
    background: var(--surface);
  }
  .tab.dragging {
    opacity: 0.45;
    cursor: grabbing;
  }
  .tab.insert-before {
    box-shadow: -2px 0 0 0 var(--acc);
  }

  .ticon { font-size: 11px; opacity: 0.85; }
  .tlabel { line-height: 1.2; }
  .tclose {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 16px;
    height: 16px;
    padding: 0;
    margin-left: 2px;
    border: none;
    border-radius: 4px;
    background: transparent;
    color: var(--dim);
    font-size: 13px;
    line-height: 1;
    opacity: 0.35;
  }
  .tab:hover .tclose,
  .tab.active .tclose {
    opacity: 0.8;
  }
  .tclose:hover {
    opacity: 1 !important;
    background: color-mix(in srgb, var(--bad) 18%, transparent);
    color: var(--bad);
  }

  .dock-body {
    flex: 1;
    min-height: 0;
    min-width: 0;
    overflow: auto;
    position: relative;
  }
  .dock-panel {
    height: 100%;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }
  .dock-panel[hidden] {
    display: none;
  }

  .splitter {
    flex: none;
    background: var(--line);
    border: none;
    border-radius: 0;
    padding: 0;
    z-index: 4;
    position: relative;
    transition: background 0.12s ease;
  }
  .splitter::after {
    content: '';
    position: absolute;
    inset: 0;
  }
  .splitter.left,
  .splitter.right {
    width: 1px;
    cursor: col-resize;
  }
  .splitter.left::after,
  .splitter.right::after {
    left: -3px;
    right: -3px;
  }
  .splitter.bottom {
    height: 1px;
    cursor: row-resize;
  }
  .splitter.bottom::after {
    top: -3px;
    bottom: -3px;
  }
  .splitter:hover,
  .splitter.active,
  .splitter:focus-visible {
    background: var(--acc);
    outline: none;
  }
  .splitter.left:hover,
  .splitter.left.active,
  .splitter.right:hover,
  .splitter.right.active {
    box-shadow: 0 0 0 1px color-mix(in srgb, var(--acc) 45%, transparent);
  }
  .splitter.bottom:hover,
  .splitter.bottom.active {
    box-shadow: 0 0 0 1px color-mix(in srgb, var(--acc) 45%, transparent);
  }

  .drop-scrim {
    position: absolute;
    inset: 30px 8px 8px;
    z-index: 15;
    pointer-events: none;
    display: grid;
    place-items: center;
    background: color-mix(in srgb, var(--acc) 12%, transparent);
    border: 1.5px dashed var(--acc);
    border-radius: 8px;
    color: var(--acc);
    font-weight: 600;
    font-size: 12px;
    text-transform: uppercase;
    letter-spacing: 0.06em;
  }

  .edge-zone {
    position: absolute;
    z-index: 25;
    display: grid;
    place-items: center;
    background: color-mix(in srgb, var(--acc) 8%, var(--panel));
    border: 1.5px dashed color-mix(in srgb, var(--acc) 55%, transparent);
    color: var(--acc);
    font-size: 11px;
    font-weight: 600;
    letter-spacing: 0.05em;
    text-transform: uppercase;
    transition: background 0.12s ease, border-color 0.12s ease;
  }
  .edge-zone.over {
    background: color-mix(in srgb, var(--acc) 22%, var(--panel));
    border-color: var(--acc);
  }
  .edge-zone.left { top: 8px; bottom: 8px; left: 8px; width: 68px; border-radius: 8px; }
  .edge-zone.right { top: 8px; bottom: 8px; right: 8px; width: 68px; border-radius: 8px; }
  .edge-zone.bottom { left: 84px; right: 84px; bottom: 8px; height: 52px; border-radius: 8px; }

  .empty-stage {
    flex: 1;
    display: grid;
    place-items: center;
    padding: 24px;
    background: var(--bg);
  }
  .empty-stage.drop-over {
    outline: 2px dashed var(--acc);
    outline-offset: -8px;
  }
  .empty-card {
    background: var(--panel);
    border: 1px solid var(--line);
    border-radius: var(--radius);
    padding: 20px 24px;
    text-align: center;
    max-width: 380px;
    display: flex;
    flex-direction: column;
    gap: 10px;
    align-items: center;
  }
  .empty-card.subtle {
    background: transparent;
    border-style: dashed;
  }
  .empty-card h3 { font-size: 14px; color: var(--txt); }
  .empty-card p { font-size: 12px; color: var(--dim); }

  @media (max-width: 820px) {
    .dock-main { flex-direction: column; }
    .dock-side { width: 100% !important; max-height: 220px; }
    .dock-bottom { height: 190px !important; }
    .splitter { display: none; }
  }
</style>
