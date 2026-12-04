<script lang="ts">
  import type { Snippet } from 'svelte';
  let { title, desc, children }: { title: string; desc?: string; children: Snippet } = $props();
</script>

<section class="card">
  <h3>{title}</h3>
  {#if desc}<p class="desc">{desc}</p>{/if}
  {@render children()}
</section>

<style>
  .card {
    background: var(--panel);
    border: 1px solid var(--line);
    border-radius: var(--radius);
    padding: 14px 16px;
  }
  h3 { font-size: 13.5px; margin-bottom: 2px; }
  .desc { color: var(--dim); font-size: 11.5px; margin-bottom: 10px; }
</style>
