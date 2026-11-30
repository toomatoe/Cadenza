using Cadenza.Core.Models;
using Cadenza.Server.Models;
using Cadenza.Server.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace Cadenza.UnitTests.Social;

/// <summary>Opening a Friends database made before songs had an origin.</summary>
[TestClass]
public sealed class MusicMigrationTests
{
    private DirectoryInfo _folder = null!;

    [TestInitialize]
    public void CreateFolder() => _folder = Directory.CreateTempSubdirectory("cadenza-migration-");

    [TestCleanup]
    public void DeleteFolder()
    {
        SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }

    [TestMethod]
    public void OldSongsReadBackAsPlainUploadsAfterTheColumnsAreAdded()
    {
        var database = Path.Combine(_folder.FullName, "old.db");
        using (var connection = new SqliteConnection($"Data Source={database}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE music (
                    id TEXT PRIMARY KEY, uploader TEXT, uploader_name TEXT NOT NULL, title TEXT NOT NULL, artist TEXT NOT NULL,
                    album TEXT NOT NULL, duration_ms INTEGER NOT NULL, format TEXT NOT NULL, sha256 TEXT NOT NULL UNIQUE, created_at INTEGER NOT NULL);
                INSERT INTO music VALUES ('old1', NULL, 'mika', 'Old Song', 'Band', '', 1000, 'mp3', 'hash', 0);
                """;
            command.ExecuteNonQuery();
        }

        var store = new SocialStore(Options.Create(new CadenzaServerOptions { Database = database }));

        Assert.IsTrue(store.FindMusic("old1") is { Title: "Old Song", Origin: MusicOrigin.Upload, SourceUrl: "" }, "Old songs read back as plain uploads");
    }
}
