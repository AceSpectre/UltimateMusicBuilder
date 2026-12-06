import { app, BrowserWindow, dialog, ipcMain, shell } from 'electron'
import { statSync } from 'fs'
import { join, resolve } from 'path'
import { homedir, tmpdir } from 'os'
import { macToolPath, packagedWorkspacePath } from './runtime-paths'
import { callCli, spawnCliAction, cancelCurrentAction, shutdownDaemon } from './cli'
import { loadVolumeConfig, saveVolumeConfig, decodeTrackPreview } from './config-volume'
import { getAppSettings, saveAppSettings, checkArcOutput } from './app-settings'
import { IPC } from '../shared/ipc-channels'
import type {
  AppSettings, CreateSeriesInput, LoopAnalysisOptions, Nus3TrackDecision, SavedPlaylist, StageAssignmentInput,
  SaveSeriesItem, SaveTrackItem, SongPresets, VolumeOverride
} from '../shared/types'

let mainWindow: BrowserWindow | null = null

if (process.platform === 'darwin') {
  process.env.PATH = macToolPath(process.env.PATH ?? '', homedir(), process.env.UV_TOOL_BIN_DIR)
}

if (process.env['NODE_ENV'] === 'test') {
  app.setPath('userData', join(tmpdir(), `umb-electron-test-${process.pid}`))
}

function getWorkspacePath(): string {
  if (process.env['UMB_WORKSPACE']) {
    return resolve(process.env['UMB_WORKSPACE'])
  }
  if (app.isPackaged) {
    // Workspace is the release root holding both the desktop/ subfolder and the standalone
    // CLI, so the GUI and the CLI share the same Resources/, Mods/, ArcOutput/.
    return packagedWorkspacePath(process.resourcesPath)
  }
  return resolve(__dirname, '..', '..', '..')
}

function createWindow(): void {
  const isMac = process.platform === 'darwin'

  mainWindow = new BrowserWindow({
    width: 1716,
    height: 820,
    minWidth: 900,
    minHeight: 600,
    ...(isMac
      ? {
          frame: true,
          titleBarStyle: 'hiddenInset' as const,
          trafficLightPosition: { x: 14, y: 20 }
        }
      : { frame: false }),
    backgroundColor: '#09090b',
    show: false,
    webPreferences: {
      preload: join(__dirname, '..', 'preload', 'index.mjs'),
      sandbox: false,
      contextIsolation: true,
      nodeIntegration: false
    }
  })

  mainWindow.on('ready-to-show', () => {
    mainWindow?.show()
  })

  mainWindow.webContents.setWindowOpenHandler(({ url }) => {
    shell.openExternal(url)
    return { action: 'deny' }
  })

  if (process.env['ELECTRON_RENDERER_URL']) {
    mainWindow.loadURL(process.env['ELECTRON_RENDERER_URL'])
  } else {
    mainWindow.loadFile(join(__dirname, '..', 'renderer', 'index.html'))
  }
}

async function applyWindowState(
  window: NodeJS.EventEmitter,
  event: 'minimize' | 'enter-full-screen' | 'leave-full-screen',
  apply: () => void,
  isApplied: () => boolean
): Promise<boolean> {
  if (isApplied()) return true

  // Windows applies the change synchronously; macOS animates it, so wait for the event there.
  let changed!: () => void
  const settled = new Promise<void>((resolveChange) => { changed = resolveChange })
  const timeout = setTimeout(changed, 5_000)
  window.on(event, changed)
  try {
    apply()
    if (!isApplied()) await settled
    return isApplied()
  } finally {
    clearTimeout(timeout)
    window.removeListener(event, changed)
  }
}

function registerIpcHandlers(): void {
  const workspace = getWorkspacePath()
  // CLI output can still arrive while the app quits, after the window is gone.
  const send = (channel: string, payload: unknown): void => {
    if (mainWindow && !mainWindow.isDestroyed()) mainWindow.webContents.send(channel, payload)
  }
  const sendLog = (line: unknown): void => send(IPC.LOG_STREAM, line)
  // Mod data logic lives in the CLI (UMB.CLI/Desktop/DesktopApi.cs); these handlers just forward.
  const api = <T>(action: string, input: unknown = {}): Promise<T> => callCli<T>(workspace, action, input, sendLog)

  ipcMain.handle(IPC.GET_WORKSPACE, () => workspace)
  ipcMain.handle(IPC.DEBUG_PING, () => ({ ok: true, workspace }))
  // Packaged builds carry the real version (set by the release action); in dev show "dev".
  ipcMain.handle(IPC.GET_APP_VERSION, () => (app.isPackaged ? app.getVersion() : 'dev'))

  ipcMain.handle(IPC.LIST_MODS, () => api('mods-list'))

  ipcMain.handle(IPC.LIST_MOD_SERIES, (_event, modPath: string) => api('mod-series-list', { modPath }))

  // Folders only: shell.openPath would also launch files.
  ipcMain.handle(IPC.OPEN_FOLDER, (_event, path: string) => {
    if (statSync(path, { throwIfNoEntry: false })?.isDirectory()) void shell.openPath(path)
  })

  ipcMain.handle(IPC.CHECK_BUILD_VOLUMES, (_event, modName: string | null) => api('build-volume-check', { modName }))

  ipcMain.handle(IPC.CHECK_SETUP, () => api('setup-check'))

  ipcMain.handle(IPC.PREVIEW_CLEANUP, (_event, modPath: string) => api('cleanup-preview', { modPath }))

  ipcMain.handle(IPC.RUN_CLEANUP, (_event, modPath: string) => api('cleanup-run', { modPath }))

  ipcMain.handle(IPC.RESET_ALL_VOLUMES, () => api('volume-reset-all'))

  ipcMain.handle(IPC.LOAD_TRACK_ORDER, (_event, seriesPath: string) => api('track-order-load', { seriesPath }))

  ipcMain.handle(IPC.SAVE_TRACK_ORDER, (_event, seriesPath: string, items: SaveTrackItem[]) =>
    api('track-order-save', { seriesPath, items }))

  ipcMain.handle(IPC.DELETE_TRACKS, (_event, seriesPath: string, filenames: string[]) =>
    api('track-delete', { seriesPath, filenames }))

  ipcMain.handle(IPC.DELETE_SERIES, (_event, seriesPath: string) => api('series-delete', { seriesPath }))

  ipcMain.handle(IPC.SAVE_SONG_PRESETS, (_event, seriesPath: string, presets: SongPresets) =>
    api('song-presets-save', { seriesPath, presets }))

  ipcMain.handle(IPC.LOAD_SERIES_ORDER, (_event, modPath: string) => api('series-order-load', { modPath }))

  ipcMain.handle(IPC.SAVE_SERIES_ORDER, (_event, modPath: string, items: SaveSeriesItem[]) =>
    api('series-order-save', { modPath, items }))

  ipcMain.handle(IPC.CREATE_SERIES, (_event, modPath: string, input: CreateSeriesInput) =>
    api('series-create', { modPath, input }))

  ipcMain.handle(IPC.SET_SERIES_ICON, (_event, modPath: string, seriesId: string, iconDataUrl: string) =>
    api('series-set-icon', { modPath, seriesId, iconDataUrl }))

  ipcMain.handle(IPC.ENSURE_VANILLA_SERIES, (_event, modPath: string, seriesId: string) =>
    api('series-ensure-vanilla', { modPath, seriesId }))

  ipcMain.handle(IPC.LIST_NUS3_SOURCES, (_event, seriesPath: string) => api('nus3-list-sources', { seriesPath }))

  ipcMain.handle(IPC.ANALYZE_LOOP_POINTS, (_event, seriesPath: string, filename: string, options?: LoopAnalysisOptions) =>
    api('nus3-analyze-loop', { filePath: join(seriesPath, filename), options }))

  ipcMain.handle(IPC.EXTRACT_WAVEFORM, (_event, seriesPath: string, filename: string, bars?: number) =>
    api('nus3-waveform', { filePath: join(seriesPath, filename), bars }))

  ipcMain.handle(IPC.GET_TRACK_DURATION, (_event, seriesPath: string, filename: string) =>
    api('nus3-duration', { filePath: join(seriesPath, filename) }))

  ipcMain.handle(IPC.GENERATE_LOOP_PREVIEW, (_event, seriesPath: string, filename: string, loopStart: number, loopEnd: number, previewLength: number) =>
    api('nus3-loop-preview', { filePath: join(seriesPath, filename), loopStart, loopEnd, previewLength }))

  ipcMain.handle(IPC.LOAD_NUS3_CONVERSIONS, (_event, seriesPath: string) => api('nus3-load-conversions', { seriesPath }))

  ipcMain.handle(IPC.CONVERT_NUS3_TRACK, (_event, seriesPath: string, decision: Nus3TrackDecision) =>
    api('nus3-convert-track', { seriesPath, trackId: decision.trackId, mode: decision.mode, candidate: decision.candidate ?? null }))

  ipcMain.handle(IPC.REJECT_NUS3_TRACK, (_event, seriesPath: string, trackId: string) =>
    api('nus3-reject', { seriesPath, trackId }))

  // Resolves an exit code (0) like the other CLI actions the renderer runs.
  ipcMain.handle(IPC.ACCEPT_NUS3_FILES, async (_event, seriesPath: string, deleteSources: boolean) => {
    await api('nus3-accept', { seriesPath, deleteSources })
    return 0
  })

  ipcMain.handle(IPC.LOAD_VOLUME_CONFIG, (_event, seriesPath: string, analyze: boolean) =>
    loadVolumeConfig(workspace, seriesPath, analyze, (line) => {
      const match = line.message.match(/^__LUFS_PROGRESS__\t(\d+)\t(\d+)\t(.+)$/)
      if (match) {
        send(IPC.VOLUME_PROGRESS, {
          completed: parseInt(match[1]),
          total: parseInt(match[2]),
          currentFile: match[3]
        })
        return
      }
      sendLog(line)
    })
  )

  ipcMain.handle(IPC.SAVE_VOLUME_CONFIG, (_event, seriesPath: string, overrides: VolumeOverride[], seriesDb?: number) =>
    saveVolumeConfig(workspace, seriesPath, overrides, seriesDb, sendLog)
  )

  ipcMain.handle(IPC.DECODE_TRACK_PREVIEW, (_event, seriesPath: string, filename: string) =>
    decodeTrackPreview(workspace, seriesPath, filename, sendLog)
  )

  ipcMain.handle(IPC.ANALYZE_EXTRACT_ICONS, (_event, compiledModPath: string, modPath: string) =>
    api('extract-icons-analyze', { compiledModPath, modPath }))

  ipcMain.handle(IPC.EXTRACT_ICONS, (_event, compiledModPath: string, modPath: string, mode: 'all' | 'missing-only') =>
    api('extract-icons-run', { compiledModPath, modPath, mode }))

  ipcMain.handle(IPC.ANALYZE_MERGE, (_event, modPaths: string[]) => api('merge-analyze', { modPaths }))

  ipcMain.handle(IPC.VALIDATE_MERGE_NAME, (_event, outputName: string) => api('merge-validate-name', { outputName }))

  ipcMain.handle(IPC.EXECUTE_MERGE, (_event, modPaths: string[], outputName: string, priorityModPath: string | null) =>
    api('merge-execute', { modPaths, outputName, priorityModPath }))

  ipcMain.handle(IPC.LOAD_MANAGE_PLAYLISTS, (_event, modPath: string) => api('playlists-load', { modPath }))

  ipcMain.handle(IPC.SAVE_MANAGE_PLAYLISTS, (_event, modPath: string, playlists: SavedPlaylist[], stages: StageAssignmentInput[]) =>
    api('playlists-save', { modPath, playlists, stages }))

  ipcMain.handle(IPC.CHECK_ARC_OUTPUT, () => checkArcOutput(workspace))

  ipcMain.handle(IPC.GET_APP_SETTINGS, () => getAppSettings(workspace))

  ipcMain.handle(IPC.SAVE_APP_SETTINGS, (_event, settings: AppSettings) =>
    saveAppSettings(workspace, settings)
  )

  ipcMain.handle(IPC.RUN_ACTION, (_event, action: string, args?: string[]) => {
    if (!mainWindow) return
    return spawnCliAction(workspace, action, args || [], sendLog)
  })

  ipcMain.handle(IPC.SELECT_FOLDER, async () => {
    if (!mainWindow) return null
    const result = await dialog.showOpenDialog(mainWindow, {
      properties: ['openDirectory']
    })
    if (result.canceled || result.filePaths.length === 0) return null
    return result.filePaths[0]
  })

  ipcMain.on(IPC.CANCEL_ACTION, () => {
    cancelCurrentAction()
  })

  ipcMain.handle(IPC.WINDOW_MINIMIZE, async () => {
    if (!mainWindow) return { ok: false, action: 'minimize' }

    const minimized = await applyWindowState(
      mainWindow,
      'minimize',
      () => mainWindow?.minimize(),
      () => mainWindow?.isMinimized() ?? false
    )
    return { ok: minimized, action: 'minimize' }
  })

  ipcMain.handle(IPC.WINDOW_FULLSCREEN, async () => {
    if (!mainWindow) {
      return { ok: false, action: 'fullscreen' }
    }

    const fullScreen = !mainWindow.isFullScreen()
    const applied = await applyWindowState(
      mainWindow,
      fullScreen ? 'enter-full-screen' : 'leave-full-screen',
      () => mainWindow?.setFullScreen(fullScreen),
      () => mainWindow?.isFullScreen() === fullScreen
    )
    return { ok: applied, action: 'fullscreen', fullScreen: mainWindow.isFullScreen() }
  })

  ipcMain.handle(IPC.WINDOW_CLOSE, () => {
    mainWindow?.close()
    return { ok: true, action: 'close' }
  })
}

app.whenReady().then(() => {
  registerIpcHandlers()
  createWindow()
})

app.on('window-all-closed', () => {
  app.quit()
})

app.on('before-quit', () => {
  shutdownDaemon()
})
