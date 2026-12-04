<script lang="ts">
  let { tone = 'dim', children }: { tone?: 'dim' | 'ok' | 'warn' | 'bad' | 'acc'; children: import('svelte').Snippet } = $props();
</script>

<span class="pill {tone}">{@render children()}</span>

<style>
  .pill {
    display: inline-block;
    background: var(--panel2);
    border: 1px solid var(--line);
    border-radius: 20px;
    padding: 1px 10px;
    font-size: 11px;
    color: var(--dim);
    white-space: nowrap;
  }
  .pill.ok { color: var(--ok); border-color: var(--ok); }
  .pill.warn { color: var(--warn); border-color: var(--warn); }
  .pill.bad { color: var(--bad); border-color: var(--bad); }
  .pill.acc { color: var(--acc); border-color: var(--acc); }
</style>
