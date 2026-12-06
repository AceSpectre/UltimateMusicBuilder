using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UMB.CLI.Desktop;
using UMB.CLI.Views;
using Sma5h.Mods.Music;
using Sma5h.Mods.Music.Helpers;
using Sma5h.Mods.Music.MusicMods.FolderMusicMod;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UMB.CLI.Services
{
    /// <summary>
    /// Track order and per-track fields for a series (tracks.csv `order` column, and
    /// song_order.toml for existing-series mods). Shared by the desktop app and the CLI's
    /// track order window.
    /// </summary>
    public class TrackOrderService
    {
        // tracks.csv columns the desktop edits, and the field each one is written from.
        private static readonly (string Column, Func<TrackFields, string> Value)[] EditableColumns =
        {
            ("title", f => f.Title), ("game", f => f.Game), ("author", f => f.Author), ("copyright", f => f.Copyright),
            ("record_type", f => f.RecordType), ("special_category", f => f.SpecialCategory), ("info1", f => f.Info1),
            ("in_soundtest", f => f.InSoundtest)
        };

        // A row whose info1 names another song plays that song in a pinch (sudden death).
        private const string PinchCategory = "sf_situationlink";

        private readonly ILogger _logger;
        private readonly IOptionsMonitor<Sma5hMusicOptions> _musicConfig;
        private readonly VanillaCatalogService _catalog;

        public TrackOrderService(
            IOptionsMonitor<Sma5hMusicOptions> musicConfig,
            VanillaCatalogService catalog,
            ILogger<TrackOrderService> logger)
        {
            _musicConfig = musicConfig;
            _catalog = catalog;
            _logger = logger;
        }

        public void Run()
        {
            Script.PrintBanner(_logger);

            var (modDir, seriesDir) = Script.PromptModAndSeries(_musicConfig, _logger);
            if (modDir == null || seriesDir == null)
                return;

            if (!File.Exists(Path.Combine(seriesDir, MusicConstants.MusicModFiles.FOLDER_MOD_TRACKS_CSV_FILE)))
            {
                _logger.LogWarning("No tracks.csv found in {SeriesDir}.", seriesDir);
                return;
            }

            var data = Load(seriesDir);
            if (data.Items.Count == 0)
            {
                _logger.LogWarning("No tracks found in {SeriesDir}.", seriesDir);
                return;
            }

            var itemIdByViewModel = new Dictionary<TrackViewModel, string>();
            var viewModels = data.Items.Select(item =>
            {
                var vm = new TrackViewModel
                {
                    OriginalIndex = item.OriginalIndex ?? -1,
                    Title = item.Title,
                    Subtitle = item.Subtitle,
                    IsVanilla = item.IsVanilla,
                    BgmId = item.BgmId,
                };
                itemIdByViewModel[vm] = item.Id;
                return vm;
            }).ToList();

            List<TrackViewModel> result;
            try
            {
                result = AvaloniaHost.ShowWindow(
                    () => new TrackOrderWindow(viewModels)
                    {
                        Title = $"Order Tracks — {Path.GetFileName(seriesDir)}"
                    },
                    w => w.Result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to launch track order window.");
                return;
            }

            if (result == null)
            {
                _logger.LogInformation("Track ordering cancelled.");
                return;
            }

            Save(seriesDir, result.Select(vm => new SaveTrackItem(itemIdByViewModel[vm], null)).ToList());
            _logger.LogInformation("Track order saved for {SeriesDir}.", seriesDir);
        }

        public TrackOrderData Load(string seriesPath) =>
            LoadUnchecked(ModPaths.ResolveUnderMods(_musicConfig, seriesPath, "Invalid series path.")).data;

        /// <summary>
        /// Saves the order (listed items first, then any left out) and edited fields to
        /// tracks.csv, declares newly used vanilla games in series.toml, and rewrites
        /// song_order.toml for existing-series mods.
        /// </summary>
        public TrackOrderData Save(string seriesPath, List<SaveTrackItem> items)
        {
            var resolvedSeriesPath = ModPaths.ResolveUnderMods(_musicConfig, seriesPath, "Invalid series path.");
            var (data, rows, headers) = LoadUnchecked(resolvedSeriesPath);
            var files = SeriesFiles.Of(resolvedSeriesPath);

            var orderedIds = items.Select(i => i.Id).ToList();
            var itemById = data.Items.ToDictionary(i => i.Id);
            var finalItems = orderedIds.Where(itemById.ContainsKey).Select(id => itemById[id])
                .Concat(data.Items.Where(i => !orderedIds.Contains(i.Id)))
                .ToList();

            var fieldsById = items.Where(i => i.Fields != null).ToDictionary(i => i.Id, i => i.Fields);
            foreach (var item in finalItems)
            {
                if (item.OriginalIndex is not int index || !fieldsById.TryGetValue(item.Id, out var fields)) continue;
                foreach (var (column, value) in EditableColumns)
                    rows[index][column] = value(fields) ?? "";
            }

            var nextHeaders = headers.ToList();
            foreach (var column in EditableColumns.Select(c => c.Column).Append("order"))
            {
                if (!nextHeaders.Contains(column)) nextHeaders.Add(column);
            }

            foreach (var row in rows)
                row["order"] = "";
            var reorderedRows = new List<CsvRow>();
            for (var position = 0; position < finalItems.Count; position++)
            {
                if (finalItems[position].OriginalIndex is not int index) continue;
                rows[index]["order"] = position.ToString(CultureInfo.InvariantCulture);
                reorderedRows.Add(rows[index]);
            }
            reorderedRows.AddRange(rows.Where(r => !reorderedRows.Contains(r)));

            TracksCsv.Write(files.Csv, reorderedRows, nextHeaders);

            // The build only accepts games declared under [[games]]; declare any newly used vanilla ones.
            VanillaTracks.EnsureSeriesGames(files.SeriesToml, rows, data.Games);

            if (data.IsExistingSeries)
                WriteSongOrder(files.SongOrder, finalItems);

            return Load(resolvedSeriesPath);
        }

        /// <summary>
        /// Deletes mod songs (by filename) and their audio, or moves them to DeletedData, then drops them from
        /// song_order.toml, other songs' pinch links, series.toml song lists and playlists.toml.
        /// </summary>
        public TrackOrderData Delete(string seriesPath, List<string> filenames)
        {
            var resolvedSeriesPath = ModPaths.ResolveUnderMods(_musicConfig, seriesPath, "Invalid series path.");
            var (data, rows, headers) = LoadUnchecked(resolvedSeriesPath);
            var files = SeriesFiles.Of(resolvedSeriesPath);
            var deleted = data.Items.Where(i => i.OriginalIndex != null && !i.IsVanilla && filenames.Contains(i.Filename)).ToList();
            if (deleted.Count == 0)
                throw new DesktopApiException("No songs to delete.");

            var deletedRows = deleted.Select(i => rows[i.OriginalIndex!.Value]).ToList();
            foreach (var row in deletedRows)
            {
                var audio = Path.Combine(resolvedSeriesPath, row.Get("filename"));
                if (File.Exists(audio) && DeletedData.Remove(_musicConfig, audio) is { } moved)
                    row["filename"] = Path.GetFileName(moved);
            }
            if (DeletedData.Keeps(_musicConfig))
                DeletedData.KeepRows(_musicConfig, resolvedSeriesPath, deletedRows, headers);

            var names = deleted.Select(i => i.Filename).ToHashSet();
            var remaining = rows.Except(deletedRows).ToList();
            foreach (var row in remaining.Where(r => names.Contains(r.Get("info1").Trim())))
            {
                row["info1"] = "";
                if (row.Get("special_category") == PinchCategory) row["special_category"] = "";
            }
            TracksCsv.Write(files.Csv, remaining, headers);

            if (data.IsExistingSeries && File.Exists(files.SongOrder))
                WriteSongOrder(files.SongOrder, data.Items.Except(deleted).ToList());
            if (File.Exists(files.SeriesToml))
                CleanupService.PruneDeadSongRefsInToml(files.SeriesToml,
                    remaining.Select(r => Path.GetFileNameWithoutExtension(r.Get("filename").Trim())).ToHashSet(StringComparer.OrdinalIgnoreCase), apply: true);
            var bgmIds = deleted.Select(i => i.BgmId).ToHashSet();
            PlaylistsToml.PruneSongs(Path.GetDirectoryName(resolvedSeriesPath)!, song => !bgmIds.Contains(song), apply: true);

            _logger.LogInformation("Deleted {Count} song(s) from {SeriesDir}.", deleted.Count, resolvedSeriesPath);
            return Load(resolvedSeriesPath);
        }

        private static void WriteSongOrder(string path, List<TrackOrderItem> items)
        {
            var ids = items.Where(i => !string.IsNullOrEmpty(i.BgmId)).ToList();
            var lines = new List<string>
            {
                "# Generated by UltimateMusicBuilder — ordering for an existing-series mod.",
                "# Listed in the order they will appear in the in-game Sound Test / My Music view.",
                "song_order = ["
            };
            lines.AddRange(ids.Select((item, i) => $"  \"{item.BgmId}\"{(i < ids.Count - 1 ? "," : "")} # {(item.IsVanilla ? "vanilla" : "mod")}"));
            lines.Add("]");
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
        }

        /// <summary>Writes the series' song presets to series.toml.</summary>
        public TrackOrderData SavePresets(string seriesPath, SongPresets presets)
        {
            var resolvedSeriesPath = ModPaths.ResolveUnderMods(_musicConfig, seriesPath, "Invalid series path.");
            var tomlPath = SeriesFiles.Of(resolvedSeriesPath).SeriesToml;
            if (!File.Exists(tomlPath))
                throw new DesktopApiException("This series has no series.toml to store presets in.");
            SeriesToml.WriteLines(tomlPath, SongPresetsToml.Write(SeriesToml.ReadLines(tomlPath), presets));
            return Load(resolvedSeriesPath);
        }

        private record SeriesFiles(string Csv, string SeriesToml, string SongOrder)
        {
            public static SeriesFiles Of(string seriesPath) => new(
                Path.Combine(seriesPath, MusicConstants.MusicModFiles.FOLDER_MOD_TRACKS_CSV_FILE),
                Path.Combine(seriesPath, MusicConstants.MusicModFiles.FOLDER_MOD_SERIES_TOML_FILE),
                Path.Combine(seriesPath, MusicConstants.MusicModFiles.FOLDER_MOD_SONG_ORDER_TOML_FILE));
        }

        private (TrackOrderData data, List<CsvRow> rows, string[] headers) LoadUnchecked(string seriesPath)
        {
            var files = SeriesFiles.Of(seriesPath);
            var catalog = _catalog.Get();
            VanillaTracks.Backfill(seriesPath, catalog);
            var (rows, headers) = TracksCsv.Read(files.Csv);
            var series = ReadSeriesToml(files.SeriesToml);
            var songOrder = SeriesToml.ReadIdList(files.SongOrder);
            var uiSeriesId = series.Id != null ? MusicConstants.InternalIds.SERIES_ID_PREFIX + series.Id : null;

            var vanillaGames = (catalog != null && series.Id != null ? VanillaTracks.Games(catalog, series.Id) : null)
                ?? new List<SeriesGame>();
            var vanillaSongs = catalog?.Songs.Where(s => s.SeriesId == uiSeriesId).Select(s => new VanillaSongOption(s.InfoId, s.Name)).ToList()
                ?? new List<VanillaSongOption>();
            string ResolveVanillaTitle(string bgmId) =>
                catalog != null && catalog.BgmTitles.TryGetValue(bgmId, out var title) ? title : FormatVanillaTitle(bgmId);

            // Custom (series.toml) games first, then vanilla series games not already declared.
            var declared = series.Games.Select(g => g.Id).ToHashSet();
            var games = series.Games.Concat(vanillaGames.Where(g => !declared.Contains(g.Id))).ToList();

            var items = OrderItems(BuildModItems(rows, seriesPath), rows, songOrder, ResolveVanillaTitle);
            var data = new TrackOrderData(Path.GetFileName(seriesPath), seriesPath, series.ExistingSeries, songOrder.Count > 0,
                games, vanillaSongs, series.Presets, items);
            return (data, rows, headers);
        }

        private record SeriesInfo(string Id, bool ExistingSeries, List<SeriesGame> Games, SongPresets Presets);

        private static SeriesInfo ReadSeriesToml(string path)
        {
            var text = File.Exists(path) ? File.ReadAllText(path) : "";
            var header = SeriesToml.ReadHeader(text);
            return new SeriesInfo(header.Id, header.ExistingSeries, SeriesToml.Games(text), SongPresetsToml.Read(text));
        }

        private static List<TrackOrderItem> BuildModItems(List<CsvRow> rows, string seriesPath)
        {
            // A track is a "pinch target" when another row's info1 references its filename.
            var referencedFilenames = rows.Select(r => r.Get("info1").Trim())
                .Where(info1 => info1.Length > 0 && !info1.StartsWith("info_"))
                .ToHashSet();

            return rows.Select((row, index) =>
            {
                var filename = row.Get("filename");
                var title = CliUtil.FirstNonEmpty(row.Get("title"), filename, $"Track {index + 1}");
                var game = row.Get("game");
                var isVanilla = FolderMusicMod.IsVanillaBgmId(filename);
                var bgmId = isVanilla ? filename
                    : filename.Length > 0 ? TracksCsv.ModBgmId(filename)
                    : $"{MusicConstants.InternalIds.UI_BGM_ID_PREFIX}track_{index}";
                return new TrackOrderItem($"mod:{index}", title, game.Length > 0 ? $"{game} - {filename}" : filename,
                    bgmId, filename, false, index, BuildFields(row), filename.Length > 0 && referencedFilenames.Contains(filename), isVanilla,
                    TracksCsv.IsMissingFile(seriesPath, filename));
            }).ToList();
        }

        private static TrackFields BuildFields(CsvRow row) => new()
        {
            Title = row.Get("title"),
            Game = row.Get("game"),
            Author = row.Get("author"),
            Copyright = row.Get("copyright"),
            RecordType = CliUtil.FirstNonEmpty(row.Get("record_type"), "original"),
            SpecialCategory = row.Get("special_category"),
            Info1 = row.Get("info1"),
            InSoundtest = CliUtil.FirstNonEmpty(row.Get("in_soundtest"), "True")
        };

        /// <summary>
        /// song_order.toml wins when present (unknown ids become locked vanilla items, unlisted
        /// mod tracks are appended); otherwise mod tracks sorted by their `order` column.
        /// </summary>
        private static List<TrackOrderItem> OrderItems(List<TrackOrderItem> modItems, List<CsvRow> rows,
            List<string> songOrder, Func<string, string> resolveVanillaTitle)
        {
            if (songOrder.Count == 0)
            {
                return modItems
                    .OrderBy(item => ParseOrder(rows[item.OriginalIndex ?? 0]) ?? int.MaxValue)
                    .ToList();
            }

            var modByBgmId = modItems.GroupBy(i => i.BgmId).ToDictionary(g => g.Key, g => g.Last());
            var seen = new HashSet<string>();
            var result = new List<TrackOrderItem>();
            var vanillaIndex = 0;
            foreach (var bgmId in songOrder)
            {
                if (modByBgmId.TryGetValue(bgmId, out var modItem))
                {
                    seen.Add(modItem.Id);
                    result.Add(modItem);
                }
                else
                {
                    result.Add(new TrackOrderItem($"vanilla:{vanillaIndex++}:{bgmId}", resolveVanillaTitle(bgmId),
                        "[vanilla] preserved from song_order.toml", bgmId, "", true, null, null, false, true));
                }
            }
            result.AddRange(modItems.Where(i => !seen.Contains(i.Id)));
            return result;
        }

        internal static int? ParseOrder(Dictionary<string, string> row) =>
            row.TryGetValue("order", out var value)
            && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var order)
                ? order : null;

        private static string FormatVanillaTitle(string bgmId) =>
            string.Join(" ", Regex.Replace(bgmId, "^ui_bgm_", "")
                .Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
    }
}
