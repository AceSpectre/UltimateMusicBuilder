using System.Text.RegularExpressions;
using Tests.Helpers;
using UMB.CLI.Desktop;
using UMB.CLI.Services;
using Xunit;

namespace Tests.Unit.Desktop
{
    public class SeriesOrderServiceTests : IDisposable
    {
        private const string DummyCsv = "filename,title,game\nx.flac,X,Game\n";

        // 1x1 transparent PNG.
        private const string PngDataUrl =
            "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

        private const string RichToml =
            "[series]\nid = \"a\"\nname = \"A\"\nexisting-series = false\nplaylist-incidence = 100\nseries-playlist = \"bgmmario\"\n\n" +
            "[[games]]\nid = \"g1\"\nname = \"Game One\"\n\n[default-track-data]\ngame = \"g1\"\n";

        private readonly DesktopWorkspace _ws = new();
        private readonly SeriesOrderService _service;
        private readonly string _modPath;

        public SeriesOrderServiceTests()
        {
            _service = new SeriesOrderService(_ws.MusicOptions(), TestCatalog.Service(), TestEnvironment.CreateLogger<SeriesOrderService>());
            _modPath = _ws.ModDir("mymod");
        }

        public void Dispose() => _ws.Dispose();

        private string WriteCustomSeries(string dir, string toml) => _ws.WriteSeries("mymod", dir, DummyCsv, toml);

        private string SeriesToml(string dir) => File.ReadAllText(Path.Combine(_modPath, dir, "series.toml"));

        private static List<SaveSeriesItem> Order(params string[] ids) => ids.Select(id => new SaveSeriesItem(id, null)).ToList();

        /// <summary>Saves every loaded item with its fields changed by <paramref name="edit"/>.</summary>
        private void SaveEdited(Action<SeriesFields> edit)
        {
            var items = _service.Load(_modPath).Items.Select(i =>
            {
                edit(i.Fields);
                return new SaveSeriesItem(i.Id, i.Fields);
            }).ToList();
            _service.Save(_modPath, items);
        }

        private static CreateSeriesInput OneGame(Action<CreateSeriesInput> edit = null)
        {
            var input = new CreateSeriesInput
            {
                SeriesId = "my_series",
                Name = "My Series",
                SeriesPlaylist = "bgm_my_series",
                Games = new List<SeriesGame> { new("first_game", "First Game") }
            };
            edit?.Invoke(input);
            return input;
        }

        // ── Load ─────────────────────────────────────────────────────────────

        [Fact]
        public void Load_ListsCustomSeriesByName_WhenNoOrderFile()
        {
            WriteCustomSeries("first", "id = \"bravo\"\nname = \"Bravo\"\n");
            WriteCustomSeries("second", "id = \"alpha\"\nname = \"Alpha\"\n");

            var data = _service.Load(_modPath);

            Assert.Equal("mymod", data.ModName);
            Assert.False(data.HasSeriesOrder);
            Assert.Equal(2, data.Items.Count);
            Assert.Equal(("series:0", "Alpha", "alpha", (string)null, 0),
                (data.Items[0].Id, data.Items[0].Name, data.Items[0].SeriesId, data.Items[0].IconDataUrl, data.Items[0].OriginalIndex));
            Assert.Equal("bravo", data.Items[1].SeriesId);
        }

        [Fact]
        public void Load_ExcludesExistingSeriesEtcDotfilesAndFoldersWithoutToml()
        {
            WriteCustomSeries("good", "id = \"good\"\nname = \"Good\"\n");
            WriteCustomSeries("existing", "id = \"ff\"\nname = \"FF\"\nexisting-series = true\n");
            WriteCustomSeries("etcdir", "id = \"etc\"\nname = \"Etc\"\n");
            WriteCustomSeries(".hidden", "id = \"h\"\nname = \"H\"\n");
            _ws.ModDir("mymod", "notoml");

            Assert.Equal(new[] { "good" }, _service.Load(_modPath).Items.Select(i => i.SeriesId));
        }

        [Fact]
        public void Load_HonoursSeriesOrder_AppendingUnlistedByName()
        {
            WriteCustomSeries("da", "id = \"a\"\nname = \"A\"\n");
            WriteCustomSeries("db", "id = \"b\"\nname = \"B\"\n");
            WriteCustomSeries("dc", "id = \"c\"\nname = \"C\"\n");
            DesktopWorkspace.WriteFile(_modPath, "series-order.toml", "order = [\n  \"c\",\n  \"a\"\n]\n");

            var data = _service.Load(_modPath);

            Assert.True(data.HasSeriesOrder);
            Assert.Equal(new[] { "c", "a", "b" }, data.Items.Select(i => i.SeriesId));
        }

        [Fact]
        public void Load_EmbedsIconAsDataUrl()
        {
            var seriesDir = WriteCustomSeries("p", "id = \"p\"\nname = \"P\"\n");
            var png = new byte[] { 0x89, 0x50, 0x4e, 0x47 };
            File.WriteAllBytes(Path.Combine(seriesDir, "icon.png"), png);

            Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), _service.Load(_modPath).Items[0].IconDataUrl);
        }

        [Fact]
        public void RejectsModPathsOutsideTheModsFolder()
        {
            var outside = Path.Combine(_ws.Root, "outside");

            Assert.Equal("Invalid mod path.", Assert.Throws<DesktopApiException>(() => _service.Load(outside)).Message);
            Assert.Equal("Invalid mod path.", Assert.Throws<DesktopApiException>(() => _service.Save(outside, new())).Message);
            Assert.Equal("Invalid mod path.", Assert.Throws<DesktopApiException>(() => _service.Create(outside, OneGame())).Message);
            Assert.Equal("Invalid mod path.", Assert.Throws<DesktopApiException>(() => _service.SetIcon(outside, "a", PngDataUrl)).Message);
        }

        // ── Create ───────────────────────────────────────────────────────────

        [Fact]
        public void Create_WritesSeriesTomlAndHeaderOnlyCsv()
        {
            var result = _service.Create(_modPath, OneGame());

            Assert.Contains("my_series", result.Items.Select(i => i.SeriesId));
            var toml = SeriesToml("my_series");
            Assert.Contains("id = \"my_series\"", toml);
            Assert.Contains("name = \"My Series\"", toml);
            Assert.Contains("playlist-incidence = 100", toml);
            Assert.DoesNotContain("series-playlist", toml);
            Assert.Contains("id = \"bgm_my_series\"\nname = \"My Series\"\nseries = [\"my_series\"]", File.ReadAllText(Path.Combine(_modPath, "playlists.toml")));
            Assert.Contains("[[games]]", toml);
            Assert.Contains("id = \"first_game\"", toml);
            Assert.Equal("filename,game,title,author,copyright,record_type,special_category,volume_db,info1,in_soundtest",
                File.ReadAllText(Path.Combine(_modPath, "my_series", "tracks.csv")).Trim());
        }

        [Fact]
        public void Create_MakesTheFirstGameTheDefaultGame()
        {
            _service.Create(_modPath, OneGame(i => i.Games = new() { new("first_game", "First"), new("second_game", "Second") }));

            var fields = _service.Load(_modPath).Items.Single(i => i.SeriesId == "my_series").Fields;
            Assert.Equal(new[] { new SeriesGame("first_game", "First"), new SeriesGame("second_game", "Second") }, fields.Games);
            var seriesDefault = SongPresetsToml.Read(SeriesToml("my_series")).SeriesDefault;
            Assert.Equal(("first_game", "original"), (seriesDefault.Game, seriesDefault.RecordType));
        }

        [Fact]
        public void Create_StartsTheSeriesBoostAtZero()
        {
            _service.Create(_modPath, OneGame());
            Assert.Contains("volume-db = 0.0", SeriesToml("my_series"));
            Assert.Equal(0, _service.Load(_modPath).Items.Single(i => i.SeriesId == "my_series").VolumeDb);
        }

        [Fact]
        public void Create_OmitsBlankSeriesPlaylist()
        {
            _service.Create(_modPath, OneGame(i => i.SeriesPlaylist = ""));
            Assert.DoesNotContain("series-playlist", SeriesToml("my_series"));
        }

        [Fact]
        public void Create_RejectsAnExistingSeriesId()
        {
            WriteCustomSeries("my_series", "id = \"my_series\"\nname = \"Existing\"\n");
            Assert.Contains("already exists", Assert.Throws<DesktopApiException>(() => _service.Create(_modPath, OneGame())).Message);
        }

        [Theory]
        [InlineData("Bad Id!")]
        [InlineData("")]
        public void Create_RejectsAnInvalidSeriesId(string seriesId)
        {
            Assert.Throws<DesktopApiException>(() => _service.Create(_modPath, OneGame(i => i.SeriesId = seriesId)));
        }

        [Fact]
        public void Create_RejectsTheReservedEtcId()
        {
            Assert.Contains("reserved", Assert.Throws<DesktopApiException>(() => _service.Create(_modPath, OneGame(i => i.SeriesId = "etc"))).Message);
        }

        [Fact]
        public void Create_RejectsABlankName()
        {
            Assert.Throws<DesktopApiException>(() => _service.Create(_modPath, OneGame(i => i.Name = "  ")));
        }

        [Fact]
        public void Create_RequiresAGame()
        {
            Assert.Contains("game", Assert.Throws<DesktopApiException>(() => _service.Create(_modPath, OneGame(i => i.Games = new()))).Message);
        }

        [Fact]
        public void Create_WritesTheIcon()
        {
            _service.Create(_modPath, OneGame(i => i.IconDataUrl = PngDataUrl));
            Assert.Equal(PngDataUrl, _service.Load(_modPath).Items.Single(i => i.SeriesId == "my_series").IconDataUrl);
        }

        [Fact]
        public void Create_RejectsANonPngIcon()
        {
            Assert.Contains("PNG", Assert.Throws<DesktopApiException>(() =>
                _service.Create(_modPath, OneGame(i => i.IconDataUrl = "data:image/jpeg;base64,AAAA"))).Message);
        }

        // ── SetIcon ──────────────────────────────────────────────────────────

        [Fact]
        public void SetIcon_WritesTheIconAndReturnsItsDataUrl()
        {
            WriteCustomSeries("da", "id = \"a\"\nname = \"A\"\n");

            Assert.Equal(PngDataUrl, _service.SetIcon(_modPath, "a", PngDataUrl));
            Assert.Equal(PngDataUrl, _service.Load(_modPath).Items[0].IconDataUrl);
        }

        [Fact]
        public void SetIcon_RejectsAnUnknownSeries()
        {
            WriteCustomSeries("da", "id = \"a\"\nname = \"A\"\n");
            Assert.Contains("not found", Assert.Throws<DesktopApiException>(() => _service.SetIcon(_modPath, "nope", PngDataUrl)).Message);
        }

        [Fact]
        public void SetIcon_RejectsANonPngIcon()
        {
            WriteCustomSeries("da", "id = \"a\"\nname = \"A\"\n");
            Assert.Contains("PNG", Assert.Throws<DesktopApiException>(() => _service.SetIcon(_modPath, "a", "data:text/plain;base64,AAAA")).Message);
        }

        // ── Save ─────────────────────────────────────────────────────────────

        [Fact]
        public void Save_WritesTheRequestedOrder_AppendingOmittedSeries()
        {
            WriteCustomSeries("da", "id = \"a\"\nname = \"A\"\n");
            WriteCustomSeries("db", "id = \"b\"\nname = \"B\"\n");
            WriteCustomSeries("dc", "id = \"c\"\nname = \"C\"\n");

            var result = _service.Save(_modPath, Order("series:2", "series:0"));

            Assert.True(result.HasSeriesOrder);
            Assert.Equal(new[] { "c", "a", "b" }, result.Items.Select(i => i.SeriesId));
            var written = File.ReadAllText(Path.Combine(_modPath, "series-order.toml"));
            Assert.Contains("# Custom series display order", written);
            Assert.Contains("order = [", written);
            Assert.Contains("    \"c\",", written);
            Assert.Contains("    \"a\",", written);
            Assert.Contains("    \"b\",", written);
        }

        [Fact]
        public void Load_ParsesSeriesFields()
        {
            WriteCustomSeries("da", RichToml);

            var fields = _service.Load(_modPath).Items[0].Fields;

            Assert.Equal("A", fields.Name);
            Assert.Equal("bgmmario", fields.SeriesPlaylist);
            Assert.Equal(100, fields.PlaylistIncidence);
            Assert.Equal(new[] { new SeriesGame("g1", "Game One") }, fields.Games);
        }

        [Fact]
        public void Load_ExposesTheSeriesPathAndDbBoost()
        {
            var seriesDir = WriteCustomSeries("da", RichToml + "volume-db = -2.5\n");

            var item = _service.Load(_modPath).Items[0];
            Assert.Equal((seriesDir, -2.5), (item.SeriesPath, item.VolumeDb));
        }

        [Fact]
        public void Save_EditsAndAddsGames_PreservingIdAndOtherTables()
        {
            WriteCustomSeries("da", RichToml);

            SaveEdited(f => f.Games = new() { new("g1", "Game One Renamed"), new("g2", "Game Two") });

            var toml = SeriesToml("da");
            Assert.Contains("name = \"Game One Renamed\"", toml);
            Assert.Contains("id = \"g2\"", toml);
            Assert.Contains("name = \"Game Two\"", toml);
            Assert.Contains("id = \"a\"", toml);
            Assert.Contains("[default-track-data]", toml);
            Assert.Equal(2, Regex.Matches(toml, @"\[\[games\]\]").Count);
            Assert.Equal(new[] { new SeriesGame("g1", "Game One Renamed"), new SeriesGame("g2", "Game Two") },
                _service.Load(_modPath).Items[0].Fields.Games);
        }

        [Fact]
        public void Save_InsertsGamesAfterTheSeriesTable_WhenThereWereNone()
        {
            WriteCustomSeries("da", "[series]\nid = \"a\"\nname = \"A\"\n\n[default-track-data]\ngame = \"x\"\n");
            Assert.Empty(_service.Load(_modPath).Items[0].Fields.Games);

            SaveEdited(f => f.Games = new() { new("g1", "G1") });

            var toml = SeriesToml("da");
            Assert.Contains("[[games]]", toml);
            Assert.Contains("id = \"g1\"", toml);
            Assert.True(toml.IndexOf("[[games]]") < toml.IndexOf("[default-track-data]"));
        }

        [Fact]
        public void Save_RemovesAllGames_WhenCleared()
        {
            WriteCustomSeries("da", RichToml);

            SaveEdited(f => f.Games = new());

            var toml = SeriesToml("da");
            Assert.DoesNotContain("[[games]]", toml);
            Assert.Contains("[series]", toml);
            Assert.Contains("[default-track-data]", toml);
        }

        [Fact]
        public void Save_WritesSeriesFields_PreservingIdAndOtherTables()
        {
            WriteCustomSeries("da", RichToml);

            SaveEdited(f =>
            {
                f.Name = "Renamed";
                f.SeriesPlaylist = "bgmother";
                f.PlaylistIncidence = 50;
            });

            var toml = SeriesToml("da");
            Assert.Contains("name = \"Renamed\"", toml);
            Assert.DoesNotContain("series-playlist", toml);
            Assert.Contains("id = \"bgmother\"", File.ReadAllText(Path.Combine(_modPath, "playlists.toml")));
            Assert.Contains("playlist-incidence = 50", toml);
            Assert.Contains("id = \"a\"", toml);
            Assert.Contains("[[games]]", toml);
            Assert.Contains("[default-track-data]", toml);
            var reloaded = _service.Load(_modPath).Items[0].Fields;
            Assert.Equal(("Renamed", "bgmother", 50), (reloaded.Name, reloaded.SeriesPlaylist, reloaded.PlaylistIncidence));
        }

        [Fact]
        public void Save_DropsSeriesPlaylist_WhenCleared()
        {
            WriteCustomSeries("da", RichToml);

            SaveEdited(f => f.SeriesPlaylist = "");

            Assert.DoesNotContain("series-playlist", SeriesToml("da"));
        }

        [Fact]
        public void Save_LeavesSongDefaultsAndTheSeriesBoostAlone()
        {
            WriteCustomSeries("da", RichToml + "author = \"Nobuo\"\nvolume-db = -2.5\n");

            SaveEdited(f => f.Name = "A2");

            var toml = SeriesToml("da");
            Assert.Contains("author = \"Nobuo\"", toml);
            Assert.Contains("volume-db = -2.5", toml);
        }

        // ── Vanilla series ───────────────────────────────────────────────────

        private SeriesOrderService VanillaService() =>
            new(_ws.MusicOptions(), TestCatalog.Service(TestCatalog.Mario()), TestEnvironment.CreateLogger<SeriesOrderService>());

        private void SaveVanillaEdited(SeriesOrderService service, Action<SeriesFields> edit)
        {
            var mario = service.Load(_modPath).VanillaItems.Single();
            edit(mario.Fields);
            service.Save(_modPath, new List<SaveSeriesItem> { new(mario.Id, mario.Fields) });
        }

        [Fact]
        public void Load_ListsVanillaSeriesWithoutAFolderUsingTheVanillaFields()
        {
            var data = VanillaService().Load(_modPath);

            Assert.Empty(data.Items);
            var mario = Assert.Single(data.VanillaItems);
            Assert.Equal(("vanilla:mario", "mario", "", true), (mario.Id, mario.SeriesId, mario.SeriesPath, mario.IsVanilla));
            Assert.Equal(("Super Mario Bros.", "bgmmario"), (mario.Fields.Name, mario.Fields.SeriesPlaylist));
            Assert.Equal(new[] { "smb", "smb3" }, mario.Fields.Games.Select(g => g.Id));
            Assert.Equal(new[] { "smb", "smb3" }, mario.LockedGameIds);
            Assert.Equal("bgmmario", mario.VanillaPlaylist);
        }

        [Fact]
        public void Load_UsesTheFolderOfAVanillaSeriesInTheMod()
        {
            var dir = WriteCustomSeries("mario", "[series]\nid = \"mario\"\nname = \"Mario\"\nexisting-series = true\nseries-playlist = \"bgmcustom\"\n");

            var data = VanillaService().Load(_modPath);

            Assert.Empty(data.Items);
            var mario = Assert.Single(data.VanillaItems);
            Assert.Equal((dir, "bgmcustom"), (mario.SeriesPath, mario.Fields.SeriesPlaylist));
        }

        [Fact]
        public void Save_LeavesAnUneditedVanillaSeriesWithoutAFolder()
        {
            SaveVanillaEdited(VanillaService(), _ => { });

            Assert.False(Directory.Exists(Path.Combine(_modPath, "mario")));
        }

        [Fact]
        public void Save_CreatesTheFolderOfAnEditedVanillaSeries()
        {
            var service = VanillaService();
            SaveVanillaEdited(service, f =>
            {
                f.PlaylistIncidence = 42;
                f.Games.Add(new SeriesGame("smb_wonder", "Super Mario Bros. Wonder"));
            });

            var toml = SeriesToml("mario");
            Assert.Contains("existing-series = true", toml);
            Assert.Contains("playlist-incidence = 42", toml);
            Assert.Contains("game = \"smb\"", toml);
            Assert.Contains("id = \"smb_wonder\"", toml);
            Assert.Equal(Path.Combine(_modPath, "mario"), service.Load(_modPath).VanillaItems.Single().SeriesPath);
        }

        [Fact]
        public void EnsureVanillaSeries_CreatesAFolderWithEveryVanillaSongOnce()
        {
            var service = VanillaService();

            var dir = service.EnsureVanillaSeries(_modPath, "mario");
            Assert.Equal(dir, service.EnsureVanillaSeries(_modPath, "mario"));

            var rows = TracksCsv.ReadLenient(Path.Combine(dir, "tracks.csv"));
            Assert.Equal(new[] { "ui_bgm_a01_smb_chijyou", "ui_bgm_a05_smb3_hikousen" }, rows.Select(r => r.Get("filename")));
            Assert.Equal(("smb", "Ground Theme", "Koji Kondo", "Nintendo"),
                (rows[0].Get("game"), rows[0].Get("title"), rows[0].Get("author"), rows[0].Get("copyright")));
            Assert.Equal(("arrange", "sf_situationlink", "info_a01_smb_chijyou"),
                (rows[1].Get("record_type"), rows[1].Get("special_category"), rows[1].Get("info1")));
        }

        [Fact]
        public void EnsureVanillaSeries_RejectsUnknownSeriesAndTakenFolders()
        {
            var service = VanillaService();
            Assert.Throws<DesktopApiException>(() => service.EnsureVanillaSeries(_modPath, "zelda"));

            _ws.ModDir("mymod", "mario");
            Assert.Contains("already exists", Assert.Throws<DesktopApiException>(() => service.EnsureVanillaSeries(_modPath, "mario")).Message);
        }

        [Fact]
        public void SetIcon_AddsAVanillaSeriesToTheMod()
        {
            VanillaService().SetIcon(_modPath, "mario", PngDataUrl);

            Assert.True(File.Exists(Path.Combine(_modPath, "mario", "icon.png")));
            Assert.Contains("existing-series = true", SeriesToml("mario"));
        }

        [Fact]
        public void Create_RejectsAVanillaSeriesId()
        {
            var error = Assert.Throws<DesktopApiException>(() => VanillaService().Create(_modPath, OneGame(i => i.SeriesId = "mario")));
            Assert.Contains("already exists", error.Message);
        }

        private const string SeriesAPlaylistsToml =
            "[[playlists]]\nid = \"bgm_a\"\nname = \"A\"\nseries = [\"a\"]\ntracks = []\n\n[[stages]]\nid = \"ui_stage_x\"\nplaylist = \"bgm_a\"\norder = 0\n";

        private string PlaylistsTomlText() => File.ReadAllText(Path.Combine(_modPath, "playlists.toml"));

        [Fact]
        public void Load_ReadsTheSeriesPlaylistFromPlaylistsToml()
        {
            WriteCustomSeries("a", RichToml);
            File.WriteAllText(Path.Combine(_modPath, "playlists.toml"), SeriesAPlaylistsToml);

            Assert.Equal("bgm_a", _service.Load(_modPath).Items.Single().Fields.SeriesPlaylist);
        }

        [Fact]
        public void Save_RenamingASeriesPlaylist_RenamesItAndItsStagesInPlaylistsToml()
        {
            WriteCustomSeries("a", RichToml.Replace("series-playlist = \"bgmmario\"\n", ""));
            File.WriteAllText(Path.Combine(_modPath, "playlists.toml"), SeriesAPlaylistsToml);

            SaveEdited(f => f.SeriesPlaylist = "bgm_b");

            Assert.Equal(SeriesAPlaylistsToml.Replace("bgm_a", "bgm_b"), PlaylistsTomlText());
        }

        [Fact]
        public void Save_PointingASeriesAtAGamePlaylist_FlagsThatPlaylistInstead()
        {
            var service = new SeriesOrderService(_ws.MusicOptions(), TestCatalog.Service(TestCatalog.Mario()), TestEnvironment.CreateLogger<SeriesOrderService>());
            WriteCustomSeries("a", RichToml.Replace("series-playlist = \"bgmmario\"\n", ""));
            File.WriteAllText(Path.Combine(_modPath, "playlists.toml"), SeriesAPlaylistsToml);
            var items = service.Load(_modPath).Items.Select(i =>
            {
                i.Fields.SeriesPlaylist = "bgmmario";
                return new SaveSeriesItem(i.Id, i.Fields);
            }).ToList();

            service.Save(_modPath, items);

            Assert.Equal(
                "[[playlists]]\nid = \"bgm_a\"\nname = \"A\"\ntracks = []\n\n[[playlists]]\nid = \"bgmmario\"\nseries = [\"a\"]\n\n" +
                "[[stages]]\nid = \"ui_stage_x\"\nplaylist = \"bgm_a\"\norder = 0\n", PlaylistsTomlText());
        }

        [Fact]
        public void Save_RejectsAGameTitlePlaylist()
        {
            WriteCustomSeries("a", RichToml);

            var error = Assert.Throws<DesktopApiException>(() => SaveEdited(f => f.SeriesPlaylist = "bgm_gametitle_a"));

            Assert.Equal("bgm_gametitle_ playlists are reserved for the build.", error.Message);
        }

        // ── Delete ───────────────────────────────────────────────────────────

        private const string SeriesA = "[series]\nid = \"a\"\nname = \"A\"\n";

        [Fact]
        public void Delete_RemovesTheSeriesFromOrderAndPlaylists()
        {
            var a = WriteCustomSeries("a", SeriesA);
            WriteCustomSeries("b", "[series]\nid = \"b\"\nname = \"B\"\n");
            _service.Save(_modPath, Order("series:0", "series:1"));
            DesktopWorkspace.WriteFile(_modPath, "playlists.toml",
                "[[playlists]]\nid = \"bgm_a\"\nseries = [\"a\"]\n\n" +
                "[[playlists]]\nid = \"bgmmix\"\nseries = [\"a\", \"b\"]\ntracks = [\n    { song = \"ui_bgm_x\", order = 0, incidence = 100 },\n]\n\n" +
                "[[stages]]\nid = \"ui_stage_x\"\nplaylist = \"bgm_a\"\norder = 0\n\n" +
                "[[stages]]\nid = \"ui_stage_y\"\nplaylist = \"bgmmix\"\norder = 0\n");

            var data = _service.Delete(a);

            Assert.False(Directory.Exists(a));
            Assert.Equal(new[] { "b" }, data.Items.Select(i => i.SeriesId));
            Assert.DoesNotContain("\"a\"", File.ReadAllText(Path.Combine(_modPath, "series-order.toml")));
            var playlists = File.ReadAllText(Path.Combine(_modPath, "playlists.toml"));
            Assert.DoesNotContain("bgm_a", playlists);
            Assert.DoesNotContain("ui_stage_x", playlists);
            Assert.DoesNotContain("ui_bgm_x", playlists);
            Assert.Contains("id = \"bgmmix\"\nseries = [\"b\"]", playlists);
            Assert.Contains("ui_stage_y", playlists);
        }

        [Fact]
        public void Delete_MovesTheFolderToDeletedDataWhenEnabled()
        {
            _ws.Options.Sma5hMusic.MoveDeletedToDeletedData = true;
            var a = WriteCustomSeries("a", SeriesA);

            _service.Delete(a);

            Assert.False(Directory.Exists(a));
            Assert.Equal(DummyCsv, File.ReadAllText(Path.Combine(_ws.Root, "Mods", "DeletedData", "mymod", "a", "tracks.csv")));
        }

        [Fact]
        public void Delete_RejectsAModFolder()
        {
            Assert.Throws<DesktopApiException>(() => _service.Delete(_modPath));
            Assert.True(Directory.Exists(_modPath));
        }
    }
}
