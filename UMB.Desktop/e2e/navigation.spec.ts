import { test, expect, type ElectronApplication, type Page } from '@playwright/test'
import { createWorkspace, seedTestDataMod, launchApp, firstWindow, closeApp, type E2EWorkspace } from './e2e-utils'

let ws: E2EWorkspace
let app: ElectronApplication

// App shell: nav, bottom panel, theme. Runtime Debug pane is the assertion surface.

// nav order — src/renderer/src/lib/actions.ts
const NAV_ITEMS: Array<{ id: string; label: string }> = [
  { id: 'build', label: 'Build & Setup' },
  { id: 'nus3-convert', label: 'Add Music' },
  { id: 'config-volume', label: 'Config Volume' },
  { id: 'order-series', label: 'Manage Series' },
  { id: 'order-tracks', label: 'Manage Songs' },
  { id: 'manage-presets', label: 'Manage Presets' },
  { id: 'manage-playlists', label: 'Manage Playlists' },
  { id: 'merge', label: 'Merge' },
  { id: 'extract-icons', label: 'Extract Icons' }
]

test.beforeAll(async () => {
  ws = createWorkspace()
  seedTestDataMod(ws, 'test-mod')
  app = await launchApp(ws)
})

test.afterAll(async () => {
  await closeApp(app)
  ws?.cleanup()
})

/** Ensures the bottom panel is expanded so the Runtime Debug pane is readable. */
async function openBottomPanel(page: Page): Promise<void> {
  const show = page.getByRole('button', { name: 'Show panel' })
  if (await show.isVisible()) await show.click()
  await expect(page.getByText('Runtime Debug')).toBeVisible()
}

async function clickNav(page: Page, label: string): Promise<void> {
  await page.getByRole('navigation').getByText(label, { exact: true }).click()
}

test('bottom panel reports a healthy bridge, the workspace, and the loaded mods', async () => {
  const page = await firstWindow(app)
  await openBottomPanel(page)

  await expect(page.getByText('bridge: ok')).toBeVisible({ timeout: 8000 })
  await expect(page.getByText('mods: loaded:1')).toBeVisible({ timeout: 8000 })
  await expect(page.getByText('last error: none')).toBeVisible()
})

test('sidebar navigates to every action view', async () => {
  const page = await firstWindow(app)
  await openBottomPanel(page)

  for (const item of NAV_ITEMS) {
    await clickNav(page, item.label)
    await expect(page.getByText(`active tab: ${item.id}`)).toBeVisible({ timeout: 8000 })
  }

  expect((await page.evaluate(() => window.electron.umb.debugPing())).ok).toBe(true)
})

test('sidebar counts each action click', async () => {
  const page = await firstWindow(app)
  await openBottomPanel(page)

  const clicksBefore = await page
    .getByText(/^action clicks: \d+$/)
    .textContent()
    .then((t) => parseInt(t!.replace('action clicks:', '').trim(), 10))

  await clickNav(page, 'Merge')
  await clickNav(page, 'Build & Setup')

  await expect(page.getByText(`action clicks: ${clicksBefore + 2}`)).toBeVisible()
})

test('bottom panel hides and re-shows from its header buttons', async () => {
  const page = await firstWindow(app)
  await openBottomPanel(page)

  await page.getByRole('button', { name: 'Hide panel' }).click()
  await expect(page.getByRole('button', { name: 'Show panel' })).toBeVisible()
  await expect(page.getByText('Runtime Debug')).toBeHidden()
  await expect(page.getByText('bridge ok', { exact: true })).toBeVisible()

  await page.getByRole('button', { name: 'Show panel' }).click()
  await expect(page.getByText('Runtime Debug')).toBeVisible()
})

test('bottom panel Ping re-runs the bridge check', async () => {
  const page = await firstWindow(app)
  await openBottomPanel(page)

  await page.getByRole('button', { name: 'Ping' }).click()
  await expect(page.getByText('bridge: ok')).toBeVisible({ timeout: 8000 })
})

test('console pane renders its empty state and every level filter', async () => {
  const page = await firstWindow(app)
  await openBottomPanel(page)

  await expect(page.getByText('0 log lines')).toBeVisible()
  for (const filter of ['Info', 'Warn', 'Error', 'All']) {
    await page.getByRole('button', { name: filter, exact: true }).click()
    await expect(page.getByText('No log entries yet.')).toBeVisible()
  }
})

test('theme toggle flips the dark class and persists the choice', async () => {
  const page = await firstWindow(app)

  const isDark = (): Promise<boolean> =>
    page.evaluate(() => document.documentElement.classList.contains('dark'))
  const stored = (): Promise<string | null> =>
    page.evaluate(() => localStorage.getItem('umb-theme'))

  const before = await isDark()
  await page.getByTitle(before ? 'Switch to light mode' : 'Switch to dark mode').click()

  expect(await isDark()).toBe(!before)
  expect(await stored()).toBe(before ? 'light' : 'dark')

  await page.getByTitle(!before ? 'Switch to light mode' : 'Switch to dark mode').click()
  expect(await isDark()).toBe(before)
})

test('mod picker in the app bar lists and selects mods', async () => {
  const page = await firstWindow(app)
  await openBottomPanel(page)

  await page.getByText('Mods/MusicMods/', { exact: true }).click()
  await expect(page.getByText('Select Mod')).toBeVisible()

  await page.getByRole('button', { name: /^test-mod/ }).click()
  await expect(page.getByText('Select Mod')).toBeHidden()
  await expect(page.getByText(/mod selections: \d+ \/ test-mod/)).toBeVisible()
})
