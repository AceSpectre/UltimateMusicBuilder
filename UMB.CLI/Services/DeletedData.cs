using Microsoft.Extensions.Options;
using Sma5h.Mods.Music;
using Sma5h.Mods.Music.Helpers;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UMB.CLI.Services
{
    /// <summary>
    /// Removes deleted songs and series: deletes them, or with MoveDeletedToDeletedData moves them to Mods/DeletedData,
    /// keeping their path below the mods folder (DeletedData/&lt;mod&gt;/&lt;series&gt;/...).
    /// </summary>
    public static class DeletedData
    {
        public const string FolderName = "DeletedData";

        public static bool Keeps(IOptionsMonitor<Sma5hMusicOptions> config) => config.CurrentValue.Sma5hMusic.MoveDeletedToDeletedData;

        /// <summary>Where a path under the mods folder goes in DeletedData.</summary>
        public static string PathFor(IOptionsMonitor<Sma5hMusicOptions> config, string path)
        {
            var modsFolder = Path.GetFullPath(config.CurrentValue.Sma5hMusic.ModPath);
            return Path.Combine(Path.GetDirectoryName(modsFolder)!, FolderName, Path.GetRelativePath(ModPaths.Root(config), path));
        }

        /// <summary>Deletes a file or folder, or moves it to DeletedData (renamed when taken); returns where it went, or null.</summary>
        public static string Remove(IOptionsMonitor<Sma5hMusicOptions> config, string path)
        {
            var isDir = Directory.Exists(path);
            if (!Keeps(config))
            {
                if (isDir) Directory.Delete(path, recursive: true);
                else File.Delete(path);
                return null;
            }

            var target = FreePath(PathFor(config, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (isDir) Directory.Move(path, target);
            else File.Move(path, target);
            return target;
        }

        /// <summary>Appends deleted tracks.csv rows to the series' tracks.csv in DeletedData, so its moved audio keeps its fields.</summary>
        public static void KeepRows(IOptionsMonitor<Sma5hMusicOptions> config, string seriesDir, List<CsvRow> rows, IEnumerable<string> headers)
        {
            var csvPath = Path.Combine(PathFor(config, seriesDir), MusicConstants.MusicModFiles.FOLDER_MOD_TRACKS_CSV_FILE);
            Directory.CreateDirectory(Path.GetDirectoryName(csvPath)!);
            var (kept, keptHeaders) = File.Exists(csvPath) ? TracksCsv.Read(csvPath) : (new List<CsvRow>(), new string[0]);
            TracksCsv.Write(csvPath, kept.Concat(rows), keptHeaders.Union(headers).ToList());
        }

        private static string FreePath(string path)
        {
            var (dir, stem, ext) = (Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
            for (var n = 2; File.Exists(path) || Directory.Exists(path); n++)
                path = Path.Combine(dir, $"{stem} ({n}){ext}");
            return path;
        }
    }
}
