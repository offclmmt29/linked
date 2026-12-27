using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Linked.Core;

namespace Linked.Tests;

public sealed class CoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("linkedtest").FullName;
    private readonly Database _db;
    private readonly Library _lib;

    public CoreTests() { _db = new(File_("bookmarks.db")); _lib = new(_db); }
    public void Dispose() { _db.Dispose(); Directory.Delete(_dir, true); }

    private string File_(string n) => Path.Combine(_dir, n);
    private static Bookmark B(string title, string url, string folder = "Work", params string[] tags) => new() { Title = title, Url = url, Folder = folder, Tags = [.. tags] };
    private static string Shape(LibraryState s) => string.Join("|", s.Folders) + "\n" + string.Join("\n", s.Bookmarks.Values.OrderBy(b => b.Id)
        .Select(b => $"{b.Id};{b.Title};{b.Url};{b.Folder};{string.Join(",", b.Tags)};{b.Notes};{b.Added:O};{b.NeedsTitle}"));
    /// <summary>What is on disk always has to match what is shown.</summary>
    private void DiskMatches() => Assert.Equal(Shape(_lib.State), Shape(Database.ReadFile(_db.Path)));

    [Theory]
    [InlineData("example.com", "https://example.com")]
    [InlineData(" http://a.b/c?d=e#f ", "http://a.b/c?d=e#f")]
    [InlineData("localhost:3000/x", "https://localhost:3000/x")]
    [InlineData("http://nas:5000", "http://nas:5000")]
    [InlineData("http://192.168.1.1", "http://192.168.1.1")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///C:/Windows/System32/calc.exe", null)]
    [InlineData("mailto:a@b.com", null)]
    [InlineData("ftp://a.b", null)]
    [InlineData("hello", null)]
    [InlineData("hello world.com", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_web_addresses_are_links(string? text, string? expected) => Assert.Equal(expected, Links.Normalize(text));

    [Fact]
    public void Same_link_ignores_www_case_scheme_and_slash()
    {
        Assert.Equal(Links.Key("https://React.dev/"), Links.Key("http://react.dev"));
        Assert.NotEqual(Links.Key("https://a.com/A"), Links.Key("https://a.com/a"));
        Assert.NotEqual(Links.Key("https://a.com/#/x"), Links.Key("https://a.com/#/y"));
    }

    [Fact]
    public void Every_change_is_saved_and_can_be_undone()
    {
        var a = _lib.Add(B("One", "https://one.com", "Work", "Docs", "docs ", "#x"));
        Assert.Equal(["docs", "x"], a.Tags.AsEnumerable());
        var b = _lib.Add(B("Two", "https://two.com", "work"));
        Assert.Equal("Work", b.Folder);
        _lib.AddMany([B("Three", "https://three.com", "Fresh"), B("Four", "https://four.com", "")]);
        Assert.Contains("Fresh", _lib.Folders);
        Assert.Contains("Imported", _lib.Folders);
        DiskMatches();

        Action[] changes =
        [
            () => _lib.Update(_lib.Find(a.Id)! with { Title = "Uno", Notes = "n\n'\"" }),
            () => _lib.Delete([a.Id, b.Id]), () => _lib.Move([a.Id], "Reading"), () => _lib.EditTags([a.Id, b.Id], ["new"], ["docs"]),
            () => _lib.AddFolder("Travel"), () => _lib.RenameFolder("Work", "WORK"), () => _lib.RenameFolder("Work", "Job"),
            () => _lib.DeleteFolder("Work", "Reading"), () => _lib.DeleteFolder("Work", null), () => _lib.RenameTag("docs", "x"), () => _lib.RemoveTag("docs"),
            () => _lib.Replace(LibraryState.Empty, "Restored"),
        ];
        foreach (var change in changes)
        {
            var before = Shape(_lib.State);
            change();
            Assert.NotEqual(before, Shape(_lib.State));
            DiskMatches();
            Assert.True(_lib.Undo());
            Assert.Equal(before, Shape(_lib.State));
            DiskMatches();
            Assert.False(_lib.Undo());
        }
    }

    [Fact]
    public void Folder_rules()
    {
        Assert.NotNull(_lib.FolderNameProblem(" "));
        Assert.NotNull(_lib.FolderNameProblem("work"));
        Assert.Null(_lib.FolderNameProblem("WORK", "Work"));
        Assert.Throws<ArgumentException>(() => _lib.AddFolder("work"));
        Assert.Throws<ArgumentException>(() => _lib.DeleteFolder("Work", "Work"));
        foreach (var f in _lib.Folders.Skip(1).ToList()) _lib.DeleteFolder(f, null);
        Assert.Throws<InvalidOperationException>(() => _lib.DeleteFolder(_lib.Folders[0], null));
    }

    [Fact]
    public void New_ids_are_never_reused_after_undo()
    {
        var a = _lib.Add(B("One", "https://one.com"));
        _lib.Undo();
        Assert.NotEqual(a.Id, _lib.Add(B("Two", "https://two.com")).Id);
    }

    [Fact]
    public void Title_found_later_survives_undo_of_another_change()
    {
        var a = _lib.Add(B("one.com", "https://one.com") with { NeedsTitle = true });
        _lib.Delete([a.Id]);
        _lib.Undo();
        _lib.Move([a.Id], "Reading");
        _lib.SetFoundTitle(a.Id, "One");
        DiskMatches();
        _lib.Undo();
        Assert.Equal(("One", "Work", false), (_lib.Find(a.Id)!.Title, _lib.Find(a.Id)!.Folder, _lib.Find(a.Id)!.NeedsTitle));
        _lib.SetFoundTitle(a.Id, "Other");
        Assert.Equal("One", _lib.Find(a.Id)!.Title);
    }

    [Fact]
    public void Finds_duplicates()
    {
        var a = _lib.Add(B("One", "https://one.com/"));
        Assert.Equal(a.Id, _lib.FindByUrl("http://one.com")?.Id);
        Assert.Null(_lib.FindByUrl("http://one.com", a.Id));
        var b = _lib.Add(B("One again", "https://one.com"));
        Assert.Equal(b.Id, _lib.FindByUrl("https://one.com", a.Id)?.Id);
    }

    [Fact]
    public void Pasted_links_are_checked()
    {
        _lib.Add(B("React", "https://react.dev"));
        var r = PastedLinks.Read("https://a.com\r\nb.org/page\n\nhttps://react.dev/\nmy shopping list\nhttps://a.com\nhttps://x.com, https://y.com", _lib);
        Assert.Equal([LinkStatus.New, LinkStatus.New, LinkStatus.AlreadySaved, LinkStatus.NotALink, LinkStatus.Repeated, LinkStatus.New, LinkStatus.New], r.Select(x => x.Status));
        Assert.Equal("https://b.org/page", r[1].Url);
    }

    [Fact]
    public void Search_finds_all_words_and_sorts()
    {
        _lib.AddMany([B("Beta docs", "https://b.com", "Work", "windows"), B("alpha", "https://a.com/docs", "Reading"), B("Gamma", "https://c.com") with { Notes = "read DOCS" }]);
        Assert.Equal(["alpha", "Beta docs", "Gamma"], Search.Run(_lib.State, new("docs")).Select(b => b.Title));
        Assert.Equal(["Beta docs"], Search.Run(_lib.State, new("docs win")).Select(b => b.Title));
        Assert.Equal(["Gamma", "Beta docs"], Search.Run(_lib.State, new("", "Work", Descending: true)).Select(b => b.Title));
        Assert.Equal(["Beta docs"], Search.Run(_lib.State, new("", null, "windows")).Select(b => b.Title));
        Assert.Empty(Search.Run(_lib.State, new("nothing")));
    }

    private const string Chrome = """
        <!DOCTYPE NETSCAPE-Bookmark-file-1>
        <TITLE>Bookmarks</TITLE>
        <H1>Bookmarks</H1>
        <DL><p>
            <DT><H3 ADD_DATE="1" PERSONAL_TOOLBAR_FOLDER="true">Bookmarks bar</H3>
            <DL><p>
                <DT><A HREF="https://a.com/?x=1&amp;y=2" ADD_DATE="1700000000" ICON="data:image/png;base64,AAA=">A &amp; B</A>
                <DT><H3>Food</H3>
                <DL><p>
                    <DT><A HREF="https://food.com" TAGS="cooking,Weeknight">Food</A>
                    <DD>Good one
                    <DT><A HREF="javascript:void(0)">Bookmarklet</A>
                </DL><p>
                <DT><A HREF="https://after.com"></A>
            </DL><p>
            <DT><A HREF="https://loose.com">Loose</A>
        </DL><p>
        """;

    [Fact]
    public void Reads_a_browser_export()
    {
        var f = HtmlBookmarks.Read(Chrome)!;
        Assert.Equal((4, 3, 1), (f.Bookmarks.Count, f.Folders, f.NotWebLinks));
        Assert.Equal(["Bookmarks bar", "Food", "Bookmarks bar", "Imported"], f.Bookmarks.Select(b => b.Folder));
        Assert.Equal(("A & B", "https://a.com/?x=1&y=2", 2023), (f.Bookmarks[0].Title, f.Bookmarks[0].Url, f.Bookmarks[0].Added.Year));
        Assert.Equal(["cooking", "weeknight"], f.Bookmarks[1].Tags.AsEnumerable());
        Assert.Equal("Good one", f.Bookmarks[1].Notes);
        Assert.Equal("after.com", f.Bookmarks[2].Title);
        Assert.Null(HtmlBookmarks.Read("<html><p>Notes <a href='https://x.com'>x</a></p></html>"));
        Assert.Null(HtmlBookmarks.Read(""));
    }

    [Fact]
    public void Html_export_can_be_read_back()
    {
        _lib.AddMany([B("A <b> & \"c\"", "https://a.com/?x=1&y=\"2\"", "R&D", "one", "two") with { Notes = "note & <i>" }, B("Ünï 日本", "https://b.com", "Work")]);
        var back = HtmlBookmarks.Read(HtmlBookmarks.Write(_lib.State.Bookmarks.Values))!.Bookmarks;
        string Line(Bookmark b) => $"{b.Title};{b.Url};{b.Folder};{string.Join(",", b.Tags)};{b.Notes}";
        Assert.Equal(_lib.State.Bookmarks.Values.Select(Line).Order(), back.Select(Line).Order());
    }

    [Fact]
    public void Suggests_tags()
    {
        _lib.AddMany([B(".NET docs", "https://learn.microsoft.com/dotnet", "Work", "docs", "csharp"), B("Serious Eats", "https://seriouseats.com", "Reading", "cooking")]);
        var s = TagSuggester.Suggest("https://learn.microsoft.com/x", "Anything", _lib);
        Assert.Contains("csharp", s);
        Assert.Contains("docs", s);
        Assert.DoesNotContain("cooking", s);
        Assert.Contains("cooking", TagSuggester.Suggest("allrecipes.com/recipes", "Best recipes", _lib));
        Assert.Empty(TagSuggester.Suggest("not a link", "", _lib));
    }

    [Fact]
    public void Tag_suggestions_keep_to_the_limits_and_reuse_existing_tags()
    {
        _lib.AddMany([B("Intro to piano", "https://music.example.com/a", "Work", "piano", "lessons"), B("Piano scales", "https://music.example.com/b", "Work", "piano")]);
        var all = _lib.State.Bookmarks.Values.SelectMany(b => b.Tags).ToHashSet();
        var s = TagSuggester.Suggest("https://music.example.com/c", "Best 2024 article about jazz improvisation harmony theory voicings", _lib, 0, 5, 2, null, "A blog post on chords");
        Assert.InRange(s.Count, 1, 5);
        Assert.Contains("piano", s);                                // same site: an existing tag is reused
        Assert.True(s.Count(t => !all.Contains(t)) <= 2);           // at most 2 brand-new tags
        Assert.DoesNotContain(s, t => t is "best" or "article" or "blog" or "post" or "2024" or "on" or "a");
        Assert.Empty(TagSuggester.Suggest("https://music.example.com/c", "jazz improvisation harmony theory", _lib, 0, 5, 0).Where(t => !all.Contains(t)));
        Assert.True(TagSuggester.Suggest("https://music.example.com/c", "jazz improvisation harmony theory voicings", _lib, 0, 2, 2).Count <= 2);
    }

    [Fact]
    public void Similar_bookmarks_lend_their_tags()
    {
        _lib.AddMany([B("Sourdough starter basics", "https://one.example.com/x", "Work", "baking")]);
        Assert.Contains("baking", TagSuggester.Suggest("https://two.example.org/y", "Sourdough starter troubleshooting", _lib));
    }

    [Fact]
    public void Turned_down_tags_are_not_suggested_again_for_that_site()
    {
        _lib.AddMany([B("Intro", "https://music.example.com/a", "Work", "piano")]);
        var before = TagSuggester.Suggest("https://www.music.example.com/b", "Piano things", _lib);
        Assert.Contains("piano", before);
        var settings = new Settings().WithRejected("music.example.com", "piano");
        var after = TagSuggester.Suggest("https://www.music.example.com/b", "Piano things", _lib, 0, 5, 2, settings.RejectedFor("music.example.com"));
        Assert.DoesNotContain("piano", after);
        Assert.Contains("piano", TagSuggester.Suggest("https://other.example.com/b", "Piano things", _lib, 0, 5, 2, settings.RejectedFor("other.example.com")));
        // it survives closing the app
        var path = File_("settings.json");
        settings.Save(path);
        Assert.Contains("piano", Settings.Load(path).RejectedFor("music.example.com"));
        Assert.Equal(5, Settings.Load(path).TagLimits.MaxTags);
    }

    [Fact]
    public void Retag_previews_without_changing_anything_and_adds_nothing_until_asked()
    {
        _lib.AddMany([B("Piano one", "https://music.example.com/a", "Work", "piano"), B("Piano two", "https://music.example.com/b", "Work")]);
        var before = Shape(_lib.State);
        var changes = new TagSuggester(_lib).Retag(new(5, 2), _ => null);
        Assert.Equal(before, Shape(_lib.State));                   // preview only
        var two = Assert.Single(changes, c => c.Bookmark.Title == "Piano two");
        Assert.Contains("piano", two.Add);
        Assert.All(changes, c => Assert.True(c.Bookmark.Tags.Length + c.Add.Length <= 5));
        _lib.AddTags(changes.ToDictionary(c => c.Bookmark.Id, c => c.Add));
        Assert.Contains("piano", _lib.State.Bookmarks[two.Bookmark.Id].Tags);
        DiskMatches();
        Assert.True(_lib.Undo());                                   // one Undo takes all of it back
        Assert.Equal(before, Shape(_lib.State));
    }

    [Fact]
    public void Backup_restore_and_prune()
    {
        var folder = File_("Backups");
        var backups = new Backups(_db, () => folder, File_("settings.json"));
        _lib.Add(B("One", "https://one.com", "Work", "t"));
        var kept = Shape(_lib.State);
        var t = new DateTime(2026, 1, 1, 9, 0, 0);
        var first = backups.Create(_lib.Count, t);
        _lib.Delete([.. _lib.State.Bookmarks.Keys]);
        _lib.Replace(Backups.Read(first), "Restored");
        Assert.Equal(kept, Shape(_lib.State));
        DiskMatches();
        for (var i = 1; i < 6; i++) backups.Create(1, t.AddDays(i));
        File.WriteAllText(Path.Combine(folder, "linked-backup-holiday.zip"), "mine");
        File.WriteAllText(Path.Combine(folder, "photo.zip"), "mine");
        backups.Prune(3);
        Assert.Equal([t.AddDays(5), t.AddDays(4), t.AddDays(3)], backups.List().Select(b => b.When));
        Assert.True(File.Exists(Path.Combine(folder, "linked-backup-holiday.zip")) && File.Exists(Path.Combine(folder, "photo.zip")));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
        Assert.Throws<InvalidDataException>(() => Backups.Read(Path.Combine(folder, "photo.zip")));
    }

    [Fact]
    public void Backup_schedule()
    {
        var now = new DateTime(2026, 5, 10, 8, 0, 0);
        Assert.True(Backups.IsDue(BackupFrequency.Daily, null, now, false));
        Assert.True(Backups.IsDue(BackupFrequency.Daily, now.AddHours(-9), now, false));
        Assert.False(Backups.IsDue(BackupFrequency.Daily, now.AddHours(-1), now, false));
        Assert.False(Backups.IsDue(BackupFrequency.Weekly, now.AddDays(-6), now, false));
        Assert.False(Backups.IsDue(BackupFrequency.OnClose, null, now, false));
        Assert.True(Backups.IsDue(BackupFrequency.OnClose, now, now, true));
    }

    [Fact]
    public void Damaged_settings_fall_back_and_good_ones_round_trip()
    {
        var p = File_("settings.json");
        Assert.Equal(new Settings(), Settings.Load(p));
        var s = new Settings { ConfirmDelete = false, OpenWith = OpenWith.Brave, KeepBackups = 5 };
        s.Save(p);
        Assert.Equal(s, Settings.Load(p));
        File.WriteAllText(p, "{ nope");
        Assert.Equal(new Settings(), Settings.Load(p));
    }

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(f(r));
    }

    [Fact]
    public async Task Gets_titles_and_copes_with_no_internet()
    {
        static HttpResponseMessage Page(byte[] body, string type) { var c = new ByteArrayContent(body); c.Headers.TryAddWithoutValidation("Content-Type", type); return new(HttpStatusCode.OK) { Content = c }; }
        using var f = new TitleFetcher(new Fake(r => r.RequestUri!.Host switch
        {
            "ok.com" => Page(Encoding.UTF8.GetBytes(new string(' ', 40000) + "<TITLE data-x>\n Tom &amp;  Jerry é </TITLE>"), "text/html; charset=utf-8"),
            "jp.com" => Page([.. "<meta charset=\"shift_jis\"><title>"u8, 0x93, 0xFA, 0x96, 0x7B, .. "</title>"u8], "text/html"),
            "pdf.com" => Page([1, 2], "application/pdf"),
            "gone.com" => new(HttpStatusCode.NotFound),
            _ => throw new HttpRequestException("offline"),
        }));
        Assert.Equal((TitleResult.Found, "Tom & Jerry é"), await f.GetAsync("https://ok.com"));
        Assert.Equal((TitleResult.Found, "日本"), await f.GetAsync("https://jp.com"));
        Assert.Equal(TitleResult.NoTitle, (await f.GetAsync("https://pdf.com")).Result);
        Assert.Equal(TitleResult.NotReached, (await f.GetAsync("https://gone.com")).Result);
        Assert.Equal(TitleResult.NotReached, (await f.GetAsync("https://off.com")).Result);
    }

    [Fact]
    public async Task Updates_need_a_known_checksum()
    {
        var file = "installer"u8.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
        string Json(string digest) => $$"""{"tag_name":"v1.1.0","assets":[{"name":"Linked-1.1.0-Setup.exe","browser_download_url":"https://github.com/{{Updates.Repository}}/releases/download/v1.1.0/x-Setup.exe","size":9{{digest}}}]}""";
        async Task<UpdateCheck> Check(string json, string v = "1.0.0") { using var u = new Updates(new Fake(_ => new(HttpStatusCode.OK) { Content = new StringContent(json) })); return await u.CheckAsync(new(v)); }
        var good = await Check(Json($",\"digest\":\"sha256:{hash}\""));
        Assert.Equal((UpdateStatus.Available, new Version(1, 1, 0)), (good.Status, good.Version));
        Assert.Equal(UpdateStatus.UpToDate, (await Check(Json(""))).Status);
        Assert.Equal(UpdateStatus.UpToDate, (await Check(Json($",\"digest\":\"sha256:{hash}\""), "1.1.0.0")).Status);
        Assert.Equal(UpdateStatus.NotReached, (await Check("oops")).Status);
        using var missing = new Updates(new Fake(_ => new(HttpStatusCode.NotFound)));
        Assert.Equal(UpdateStatus.NotSetUp, (await missing.CheckAsync(new(1, 0))).Status);
        using var dl = new Updates(new Fake(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(file) }));
        await dl.DownloadAsync(good, File_("a.exe"), new Progress<double>(), default);
        await Assert.ThrowsAsync<InvalidDataException>(() => dl.DownloadAsync(good with { Sha256 = "00" }, File_("b.exe"), new Progress<double>(), default));
        Assert.False(File.Exists(File_("b.exe")));
    }

    [Fact]
    public void Ten_thousand_bookmarks_stay_fast()
    {
        _lib.AddMany(Enumerable.Range(0, 10000).Select(i => B($"Page number {i} about topic{i % 97}", $"https://site{i % 500}.com/p/{i}", "Work", $"tag{i % 40}")));
        var t = Stopwatch.StartNew();
        for (var i = 0; i < 5; i++) Assert.NotEmpty(Search.Run(_lib.State, new($"topic{i}")));
        TagSuggester.Suggest("https://site1.com/new", "Another page about topic5", _lib);
        Assert.True(t.ElapsedMilliseconds < 2000, $"{t.ElapsedMilliseconds} ms");
        DiskMatches();
    }
}
