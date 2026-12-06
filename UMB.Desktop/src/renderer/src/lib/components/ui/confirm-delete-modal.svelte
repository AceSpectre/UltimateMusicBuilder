<script lang="ts">
  import Trash2 from '@lucide/svelte/icons/trash-2'
  import type { Snippet } from 'svelte'
  import { _ } from 'svelte-i18n'
  import Modal from '$lib/components/ui/modal.svelte'

  // Song and series delete confirmation; the note says where deleted files go.
  let {
    title,
    deleting,
    onConfirm,
    onCancel,
    children
  }: { title: string; deleting: boolean; onConfirm: () => void; onCancel: () => void; children: Snippet } = $props()
</script>

<Modal maxWidth="440px">
  <div class="flex flex-col gap-3 px-5 py-4">
    <h3 class="text-[13.5px] font-semibold">{title}</h3>
    {@render children()}
    <p class="text-[12px] text-muted-foreground">{$_('common.deletedDataNote')}</p>
  </div>
  {#snippet footer()}
    <button onclick={onCancel} disabled={deleting} class="btn">{$_('common.cancel')}</button>
    <button onclick={onConfirm} disabled={deleting} class="btn-danger">
      <Trash2 size={14} />
      {deleting ? $_('common.deleting') : $_('common.delete')}
    </button>
  {/snippet}
</Modal>
