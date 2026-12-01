using FluentAssertions;
using LammeCAD.Application.Exchange;
using LammeCAD.Infrastructure.Settings;
using Xunit;

namespace LammeCAD.Infrastructure.Tests.Settings;

/// <summary>Spec 18 § 6 (L7-e) : favoris et derniers symboles insérés, hors document (<c>library-prefs.json</c>).</summary>
public sealed class LibraryPrefsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lammecad-libprefs-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private string File_ => Path.Combine(_dir, LibraryPrefsStore.FileName);
    private LibraryPrefsStore Store(IAtomicFileWriter? writer = null) => new(_dir, writer);

    private void Put(string content)
    {
        Directory.CreateDirectory(_dir);
        System.IO.File.WriteAllText(File_, content);
    }

    [Fact]
    public void A_missing_file_gives_empty_preferences()
    {
        var p = Store().Load();
        p.Favorites.Should().BeEmpty();
        p.Recent.Should().BeEmpty();
    }

    [Fact]
    public void Preferences_round_trip_and_unknown_keys_are_kept()
    {
        Store().Save(new LibraryPrefs(new[] { "iec.contact.no", "inconnu.disparu" }, new[] { "b", "a" }));
        var p = Store().Load();
        p.Favorites.Should().Equal("iec.contact.no", "inconnu.disparu");
        p.Recent.Should().Equal("b", "a");
        Path.GetFileName(File_).Should().Be("library-prefs.json");
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("[1,2,3]")]
    [InlineData("null")]
    [InlineData("{\"favorites\":42}")]
    [InlineData("{\"favorites\":[{}],\"recent\":[]}")]
    [InlineData("")]
    public void An_unreadable_file_gives_empty_preferences_without_exception(string content)
    {
        Put(content);
        var p = Store().Load();
        p.Favorites.Should().BeEmpty();
        p.Recent.Should().BeEmpty();
    }

    [Fact]
    public void An_oversized_file_is_ignored()
    {
        Put("{\"favorites\":[\"a\"],\"recent\":[],\"x\":\"" + new string('x', LibraryPrefsStore.MaxBytes) + "\"}");
        Store().Load().Favorites.Should().BeEmpty();
    }

    [Fact]
    public void Entries_are_cleaned_recent_is_capped_to_thirty_and_the_file_stays_within_256_kib()
    {
        var recent = Enumerable.Range(0, 50).Select(i => "r" + i).Prepend("r3").ToList();
        var favorites = Enumerable.Range(0, 5000).Select(i => new string('k', 100) + i).Concat(new[] { "", "  ", null!, new string('z', 10_000) }).ToList();
        Store().Save(new LibraryPrefs(favorites, recent));
        new FileInfo(File_).Length.Should().BeLessOrEqualTo(LibraryPrefsStore.MaxBytes);
        var p = Store().Load();
        p.Recent.Should().HaveCount(LibraryPrefsStore.MaxRecent).And.OnlyHaveUniqueItems();
        p.Recent[0].Should().Be("r3");
        p.Favorites.Should().NotBeEmpty().And.OnlyContain(k => !string.IsNullOrWhiteSpace(k) && k.Length <= LibraryPrefsStore.MaxKeyLength);
    }

    private sealed class FailingWriter : IAtomicFileWriter
    {
        public bool Exists(string path) => System.IO.File.Exists(path);
        public void Write(string path, Action<Stream> write, bool overwrite) => throw new IOException("disque plein");
    }

    [Fact]
    public void A_failed_write_leaves_the_previous_file_intact()
    {
        Store().Save(new LibraryPrefs(new[] { "a" }, Array.Empty<string>()));
        FluentActions.Invoking(() => Store(new FailingWriter()).Save(LibraryPrefs.Empty)).Should().Throw<IOException>();
        Store().Load().Favorites.Should().Equal("a");
    }
}
