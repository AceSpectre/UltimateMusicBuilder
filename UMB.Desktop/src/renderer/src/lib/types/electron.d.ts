// Domain types live in src/shared/types.ts (single source shared with the main
// process and preload); this module re-exports them for renderer imports and
// declares the window.electron bridge surface.
export * from '$shared/types'

import type {
  AppSettings,
  CreateSeriesInput,
  DebugPingResult,
  ExtractIconsAnalysis,
  ExtractIconsResult,
  LogLine,
  LoopAnalysisOptions,
  ManagePlaylistsData,
  MergeAnalysis,
  MergeResult,
  ModInfo,
  ModSeriesInfo,
  Nus3AnalysisResult,
  Nus3ConversionMeta,
  Nus3SourceTrack,
  Nus3TrackDecision,
  SavedPlaylist,
  SaveSeriesItem,
  SaveTrackItem,
  SeriesOrderData,
  SongPresets,
  SetupStatus,
  StageAssignmentInput,
  SuspiciousVolumeTrack,
  TrackOrderData,
  VolumeConfigData,
  VolumeOverride,
  VolumeProgress,
  WindowActionResult
} from '$shared/types'

export interface UmbApi {
  readonly platform: NodeJS.Platform
  getAppVersion(): Promise<string>
  debugPing(): Promise<DebugPingResult>
  listMods(): Promise<ModInfo[]>
  listModSeries(modPath: string): Promise<ModSeriesInfo[]>
  openFolder(path: string): Promise<void>
  checkBuildVolumes(modName: string | null): Promise<SuspiciousVolumeTrack[]>
  checkSetup(): Promise<SetupStatus>
  /** Every entry cleaning the mod would remove; runCleanup removes them and returns what it removed. */
  previewCleanup(modPath: string): Promise<CleanupItem[]>
  runCleanup(modPath: string): Promise<CleanupItem[]>
  resetAllVolumes(): Promise<void>
  loadTrackOrder(seriesPath: string): Promise<TrackOrderData>
  saveTrackOrder(seriesPath: string, items: SaveTrackItem[]): Promise<TrackOrderData>
  deleteTracks(seriesPath: string, filenames: string[]): Promise<TrackOrderData>
  deleteSeries(seriesPath: string): Promise<SeriesOrderData>
  saveSongPresets(seriesPath: string, presets: SongPresets): Promise<TrackOrderData>
  loadSeriesOrder(modPath: string): Promise<SeriesOrderData>
  saveSeriesOrder(modPath: string, items: SaveSeriesItem[]): Promise<SeriesOrderData>
  createSeries(modPath: string, input: CreateSeriesInput): Promise<SeriesOrderData>
  setSeriesIcon(modPath: string, seriesId: string, iconDataUrl: string): Promise<string>
  /** The folder of a vanilla series in the mod, created with every vanilla song on first use. */
  ensureVanillaSeries(modPath: string, seriesId: string): Promise<string>
  listNus3Sources(seriesPath: string): Promise<Nus3SourceTrack[]>
  analyzeLoopPoints(seriesPath: string, filename: string, options?: LoopAnalysisOptions): Promise<Nus3AnalysisResult>
  loadNus3Conversions(seriesPath: string): Promise<Record<string, Nus3ConversionMeta>>
  convertNus3Track(seriesPath: string, decision: Nus3TrackDecision): Promise<boolean>
  rejectNus3Track(seriesPath: string, trackId: string): Promise<void>
  acceptNus3Files(seriesPath: string, deleteSources: boolean): Promise<number>
  loadVolumeConfig(seriesPath: string, analyze?: boolean): Promise<VolumeConfigData>
  saveVolumeConfig(seriesPath: string, overrides: VolumeOverride[], seriesDb?: number): Promise<void>
  decodeTrackPreview(seriesPath: string, filename: string): Promise<string | null>
  extractWaveform(seriesPath: string, filename: string, bars?: number): Promise<number[]>
  getTrackDuration(seriesPath: string, filename: string): Promise<number>
  generateLoopPreview(seriesPath: string, filename: string, loopStartSec: number, loopEndSec: number, previewLength: number): Promise<string | null>
  analyzeExtractIcons(compiledModPath: string, modPath: string): Promise<ExtractIconsAnalysis>
  extractIcons(compiledModPath: string, modPath: string, mode: 'all' | 'missing-only'): Promise<ExtractIconsResult>
  analyzeMerge(modPaths: string[]): Promise<MergeAnalysis>
  validateMergeName(name: string): Promise<string | null>
  executeMerge(modPaths: string[], outputName: string, priorityModPath: string | null): Promise<MergeResult>
  loadManagePlaylists(modPath: string): Promise<ManagePlaylistsData>
  saveManagePlaylists(modPath: string, playlists: SavedPlaylist[], stages: StageAssignmentInput[]): Promise<ManagePlaylistsData>
  getWorkspace(): Promise<string>
  checkArcOutput(): Promise<boolean>
  getAppSettings(): Promise<AppSettings>
  saveAppSettings(settings: AppSettings): Promise<void>
  runAction(action: string, args?: string[]): Promise<void>
  selectFolder(): Promise<string | null>
  cancelAction(): void
  subscribeLogs(cb: (line: LogLine) => void): () => void
  subscribeVolumeProgress(cb: (progress: VolumeProgress) => void): () => void
  windowMinimize(): Promise<WindowActionResult>
  windowFullscreen(): Promise<WindowActionResult>
  windowClose(): Promise<WindowActionResult>
}

declare global {
  interface Window {
    electron: {
      umb: UmbApi
    }
  }
}
