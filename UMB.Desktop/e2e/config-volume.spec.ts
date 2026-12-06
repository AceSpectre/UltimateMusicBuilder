import { test, expect, type ElectronApplication } from '@playwright/test'
import { readFileSync } from 'fs'
import { join } from 'path'
import {
  launchApp,
  firstWindow,
  closeApp,
  repoRoot,
  copyConfiguredSeries,
  createWorkspace,
  seedTestDataMod,
  hasGameResources,
  hasTool,
  type E2EWorkspace
} from './e2e-utils'

let app: ElectronApplication
let series: { dir: string; cleanup(): void }

test.describe.configure({ timeout: 240_000 }) // real LUFS + daemon bootstrap

test.beforeAll(async () => {
  series = copyConfiguredSeries('dev')
  app = await launchApp(repoRoot())
})
test.afterAll(async () => { await closeApp(app); series?.cleanup() })

test('analyze returns per-track LUFS + auto-gain matching the CLI gain formula', async () => {
  test.skip(
    !hasGameResources() || !hasTool('ffmpeg') || !hasTool('dotnet'),
    'requires local game resources + ffmpeg + dotnet daemon'
  )
  const page = await firstWindow(app)
  const data = await page.evaluate((sp) => window.electron.umb.loadVolumeConfig(sp, true), series.dir)

  expect(data.ffmpegAvailable).toBe(true)
  expect(data.items.length).toBe(13)
  // The app runs the dev CLI, so its appsettings.json holds the expected LUFS options.
  const settingsText = readFileSync(join(repoRoot(), 'UMB.CLI', 'bin', 'Debug', 'net8.0', 'appsettings.json'), 'utf8')
  const lufs = JSON.parse(settingsText.replace(/^﻿/, '')).Sma5hMusic.LufsNormalization
  expect(data.targetLufs).toBe(lufs.TargetLufs)
  expect(data.maxGainDb).toBe(lufs.MaxGainDb)

  for (const item of data.items) {
    expect(item.hasMeasurement).toBe(true)
    const expected = Math.min(data.targetLufs - item.measuredLufs, data.maxGainDb)
    expect(item.autoGainDb).toBeCloseTo(expected, 1)
  }
})

test('save writes the per-track dB boost into the tracks.csv volume_db column', async () => {
  // daemon-routed: dotnet only
  test.skip(!hasTool('dotnet'), 'requires dotnet for the CLI daemon')
  const page = await firstWindow(app)
  await page.evaluate(
    (sp) => window.electron.umb.saveVolumeConfig(sp, [{ originalIndex: 0, db: -6 }]),
    series.dir
  )
  const csv = readFileSync(join(series.dir, 'tracks.csv'), 'utf8').split(/\r?\n/).filter((l) => l.trim())
  const header = csv[0].split(',')
  const volIdx = header.indexOf('volume_db')
  expect(volIdx).toBeGreaterThanOrEqual(0)
  expect(csv[1].split(',')[volIdx]).toBe('-6.0')
  expect(csv[2].split(',')[volIdx]).toBe('0')
})

test.describe('UI', () => {
  let ws: E2EWorkspace
  let uiApp: ElectronApplication

  test.beforeAll(async () => {
    test.skip(!hasTool('dotnet'), 'requires dotnet for the CLI daemon')
    ws = createWorkspace()
    seedTestDataMod(ws, 'test-mod')
    uiApp = await launchApp(ws)
  })
  test.afterAll(async () => { await closeApp(uiApp); ws?.cleanup() })

  test('editing the dB boost of a selected row sets every selected row', async () => {
    const page = await firstWindow(uiApp)
    await page.getByText('Config Volume').first().click()
    await page.getByRole('button', { name: 'dev' }).first().click()

    const rows = page.getByRole('row').filter({ has: page.getByRole('spinbutton') })
    await rows.first().waitFor({ timeout: 30_000 })
    await rows.nth(0).getByRole('cell').first().click()
    await rows.nth(2).getByRole('cell').first().click({ modifiers: ['Shift'] })
    await rows.nth(4).getByRole('cell').first().click({ modifiers: ['ControlOrMeta'] })

    await rows.nth(1).getByRole('spinbutton').fill('-3')
    for (const i of [0, 1, 2, 4]) await expect(rows.nth(i).getByRole('spinbutton')).toHaveValue('-3')
    await expect(rows.nth(3).getByRole('spinbutton')).not.toHaveValue('-3')
  })
})
