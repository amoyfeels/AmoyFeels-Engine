<script lang="ts">
  let { label, value, unit = '', tone = 'default' }: { label: string; value: string; unit?: string; tone?: 'default' | 'accent' } = $props();
</script>

<div class="tile" class:accent={tone === 'accent'}>
  <div class="value">{value}<span class="unit">{unit}</span></div>
  <div class="label">{label}</div>
</div>

<style>
  .tile {
    background: var(--panel2);
    border: 1px solid var(--line);
    border-radius: var(--radius-sm);
    padding: 10px 12px;
    min-width: 110px;
  }
  .tile.accent { border-color: var(--acc); }
  .value { font-size: 22px; font-weight: 700; line-height: 1.15; }
  .unit { font-size: 11px; color: var(--dim); margin-left: 3px; font-weight: 400; }
  .label { color: var(--dim); font-size: 10.5px; text-transform: uppercase; letter-spacing: .6px; }
</style>
