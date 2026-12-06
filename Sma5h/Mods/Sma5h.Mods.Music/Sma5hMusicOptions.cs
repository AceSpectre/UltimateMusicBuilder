using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System.Collections.Generic;

namespace Sma5h.Mods.Music
{
    public class Sma5hMusicOptions : Sma5hOptions
    {
        public Sma5hMusicOptionsSection Sma5hMusic { get; set; }

        public class Sma5hMusicOptionsSection
        {
            public Sma5hMusicOptionsAutoPlaylistsSection PlaylistMapping { get; set; }
            public bool EnableAudioCaching { get; set; }
            public string AudioConversionFormat { get; set; }
            public string AudioConversionFormatFallBack { get; set; }
            public string DefaultLocale { get; set; }
            public string ModPath { get; set; }
            public string CachePath { get; set; }
            public float GlobalVolumeDb { get; set; }
            /// <summary>Experimental: also apply the global and series dB boosts to vanilla songs.</summary>
            public bool ApplyVolumeToVanilla { get; set; }
            /// <summary>Every mod sound test song joins bgmsmashbtl (the Smash Battle playlist), at <see cref="SmashBattleIncidence"/>.</summary>
            public bool AddModSongsToSmashBattle { get; set; } = true;
            public ushort SmashBattleIncidence { get; set; }
            /// <summary>Turns on album selection (My Music) on every stage.</summary>
            public bool EnableAlbumSelectionOnAllStages { get; set; } = true;
            /// <summary>Songs and series deleted in the desktop app move to Mods/DeletedData instead of being deleted.</summary>
            public bool MoveDeletedToDeletedData { get; set; }
            public LufsNormalizationOptions LufsNormalization { get; set; } = new();
        }

        public class Sma5hMusicOptionsAutoPlaylistsSection
        {
            [JsonConverter(typeof(StringEnumConverter))]
            public PlaylistGeneration GenerationMode { get; set; }
            public ushort AutoMappingIncidence { get; set; }
            public Dictionary<string, string> AutoMapping { get; set; }
        }

        public class LufsNormalizationOptions
        {
            public bool Enabled { get; set; } = true;
            public float TargetLufs { get; set; } = -11.0f;
            public float MaxGainDb { get; set; } = 12.0f;
            // ffmpeg is resolved from the system PATH only (install via choco/brew/apt).
            // Filename for the per-series cache file. Location is always derived from the
            // audio file's directory — every series folder gets its own copy alongside tracks.csv.
            public string LufsCacheFileName { get; set; } = "LUFS.csv";
        }

        public enum PlaylistGeneration
        {
            Manual = 0,
            OnlyMissingSongs = 1,
            AllSongs = 2
        }
    }
}
