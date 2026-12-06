export interface Selection {
  ids: Set<string>
  anchor: string | null
}

export interface Modifiers {
  shift: boolean
  toggle: boolean
}

/** Shift selects the range from the anchor, Ctrl/Cmd toggles one row (Ctrl+Shift adds the range), a plain click selects only that row. */
export function nextSelection({ ids, anchor }: Selection, id: string, order: string[], { shift, toggle }: Modifiers): Selection {
  if (shift && anchor !== null && order.includes(anchor)) {
    const [from, to] = [order.indexOf(anchor), order.indexOf(id)].sort((a, b) => a - b)
    return { ids: new Set([...(toggle ? ids : []), ...order.slice(from, to + 1)]), anchor }
  }
  if (toggle) {
    const next = new Set(ids)
    if (!next.delete(id)) next.add(id)
    return { ids: next, anchor: id }
  }
  return { ids: new Set([id]), anchor: id }
}

/** Shift/Ctrl row selection for a table whose row actions act on every selected row. Call during component init. */
export function createMultiSelect<T>(key: (item: T) => string) {
  let selection = $state.raw<Selection>({ ids: new Set(), anchor: null })
  const has = (item: T): boolean => selection.ids.has(key(item))

  return {
    has,
    /** Row mousedown. A plain click on a control in a selected row keeps the selection, so the control acts on all of it. */
    click(event: MouseEvent, item: T, items: T[]) {
      const shift = event.shiftKey
      const toggle = event.ctrlKey || event.metaKey
      if (shift || toggle) event.preventDefault()
      else if (has(item) && (event.target as Element | null)?.closest('input, select, textarea, button')) return
      selection = nextSelection(selection, key(item), items.map(key), { shift, toggle })
    },
    /** Keyboard focus moving into a row outside the selection selects only that row. */
    focus(item: T) {
      if (!has(item)) selection = { ids: new Set([key(item)]), anchor: key(item) }
    },
    /** The rows of `items` an action on `item` affects: the selected ones when `item` is selected, else just `item`. */
    targets(items: T[], item: T): T[] {
      return has(item) ? items.filter(has) : [item]
    },
    selected(items: T[]): T[] {
      return items.filter(has)
    },
    clear() {
      selection = { ids: new Set(), anchor: null }
    }
  }
}
