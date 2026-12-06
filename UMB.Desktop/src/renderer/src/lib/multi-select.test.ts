import { describe, expect, it, vi } from 'vitest'
import { createMultiSelect, nextSelection, type Selection } from './multi-select.svelte'

const ORDER = ['1', '2', '3', '4', '5']
const none: Selection = { ids: new Set(), anchor: null }
const plain = { shift: false, toggle: false }
const shift = { shift: true, toggle: false }
const ctrl = { shift: false, toggle: true }
const ids = (s: Selection) => [...s.ids].sort()

describe('nextSelection', () => {
  it('a plain click selects only that row and anchors it', () => {
    const s = nextSelection({ ids: new Set(['1', '2']), anchor: '1' }, '3', ORDER, plain)
    expect(ids(s)).toEqual(['3'])
    expect(s.anchor).toBe('3')
  })

  it('shift-clicking 1 then 4 selects 1 to 4 inclusive', () => {
    const s = nextSelection(nextSelection(none, '1', ORDER, plain), '4', ORDER, shift)
    expect(ids(s)).toEqual(['1', '2', '3', '4'])
    expect(s.anchor).toBe('1')
  })

  it('shift selects upwards too and a second shift-click moves the range end', () => {
    const anchored = nextSelection(none, '4', ORDER, plain)
    expect(ids(nextSelection(anchored, '2', ORDER, shift))).toEqual(['2', '3', '4'])
    const moved = nextSelection(nextSelection(anchored, '1', ORDER, shift), '5', ORDER, shift)
    expect(ids(moved)).toEqual(['4', '5'])
  })

  it('ctrl-clicking 1 and 4 selects only those two, and ctrl again deselects', () => {
    const s = nextSelection(nextSelection(none, '1', ORDER, ctrl), '4', ORDER, ctrl)
    expect(ids(s)).toEqual(['1', '4'])
    expect(ids(nextSelection(s, '1', ORDER, ctrl))).toEqual(['4'])
  })

  it('ctrl+shift adds the range to the selection', () => {
    const s = nextSelection(nextSelection(none, '1', ORDER, ctrl), '3', ORDER, ctrl)
    expect(ids(nextSelection(s, '5', ORDER, { shift: true, toggle: true }))).toEqual(['1', '3', '4', '5'])
  })

  it('shift with no anchor in view acts as a plain click', () => {
    expect(ids(nextSelection(none, '3', ORDER, shift))).toEqual(['3'])
    expect(ids(nextSelection({ ids: new Set(['9']), anchor: '9' }, '3', ORDER, shift))).toEqual(['3'])
  })
})

describe('createMultiSelect', () => {
  const rows = ORDER.map((id) => ({ id }))
  const row = (id: string) => rows.find((r) => r.id === id)!
  const event = (mods: Partial<MouseEvent> = {}, control = false) =>
    ({ shiftKey: false, ctrlKey: false, metaKey: false, preventDefault: vi.fn(), target: { closest: () => (control ? {} : null) }, ...mods }) as unknown as MouseEvent

  function select() {
    return createMultiSelect<{ id: string }>((r) => r.id)
  }

  it('actions on a selected row target every visible selected row', () => {
    const s = select()
    s.click(event(), row('1'), rows)
    s.click(event({ shiftKey: true }), row('3'), rows)
    expect(s.targets(rows, row('2'))).toEqual([row('1'), row('2'), row('3')])
    expect(s.targets(rows.slice(1), row('2'))).toEqual([row('2'), row('3')])
  })

  it('actions on an unselected row target only that row', () => {
    const s = select()
    s.click(event({ ctrlKey: true }), row('1'), rows)
    expect(s.targets(rows, row('5'))).toEqual([row('5')])
  })

  it('Cmd toggles like Ctrl and modified clicks stop text selection', () => {
    const s = select()
    const e = event({ metaKey: true })
    s.click(event({ metaKey: true }), row('2'), rows)
    s.click(e, row('4'), rows)
    expect(s.selected(rows)).toEqual([row('2'), row('4')])
    expect(e.preventDefault).toHaveBeenCalled()
  })

  it('a plain click on a control in a selected row keeps the selection', () => {
    const s = select()
    s.click(event({ ctrlKey: true }), row('1'), rows)
    s.click(event({ ctrlKey: true }), row('2'), rows)
    s.click(event({}, true), row('2'), rows)
    expect(s.selected(rows)).toEqual([row('1'), row('2')])

    s.click(event(), row('2'), rows)
    expect(s.selected(rows)).toEqual([row('2')])
  })

  it('focus selects an unselected row alone and leaves a selected one', () => {
    const s = select()
    s.click(event({ ctrlKey: true }), row('1'), rows)
    s.click(event({ ctrlKey: true }), row('2'), rows)
    s.focus(row('2'))
    expect(s.selected(rows)).toHaveLength(2)
    s.focus(row('5'))
    expect(s.selected(rows)).toEqual([row('5')])
    s.clear()
    expect(s.selected(rows)).toEqual([])
  })
})
