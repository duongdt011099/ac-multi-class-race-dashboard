using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MulticlassRace.Data;
using MulticlassRace.Infrastructure;
using MulticlassRace.Services.Teams;

namespace MulticlassRace.Services.Database;

public class DatabaseTransferService : IDatabaseTransferService
{
    /// <summary>
    /// Only in exported files: the uploaded logos of careers and teams, which the app itself keeps in a folder. An
    /// older version of the app ignores the table.
    /// </summary>
    private const string LogoTable = "__ExportedLogos";

    private readonly AppDbContext _context;
    private readonly ITeamLogoStorage _logos;
    private readonly ILogger<DatabaseTransferService> _logger;
    private readonly string _safetyCopyFolder;

    public DatabaseTransferService(AppDbContext context, ITeamLogoStorage logos, ILogger<DatabaseTransferService> logger)
        : this(context, logos, logger, AppPaths.BackupsDirectory)
    {
    }

    public DatabaseTransferService(
        AppDbContext context, ITeamLogoStorage logos, ILogger<DatabaseTransferService> logger, string safetyCopyFolder)
    {
        _context = context;
        _logos = logos;
        _logger = logger;
        _safetyCopyFolder = safetyCopyFolder;
    }

    public async Task<string> ExportAsync(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            throw new InvalidOperationException(AppText.Get("err.db.folder"));
        }

        var path = Path.Combine(folder, $"multiclass-race-{DateTime.Now:yyyyMMdd-HHmmss}.db");

        await Task.Run(() => WriteExport(path));

        return path;
    }

    public async Task<string> ImportAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new InvalidOperationException(AppText.Get("err.db.missing"));
        }

        ValidateImportFile(filePath);

        Directory.CreateDirectory(_safetyCopyFolder);
        var safetyCopy = NewSafetyCopyPath();

        await Task.Run(() =>
        {
            WriteExport(safetyCopy);

            try
            {
                using var source = new SqliteConnection(ReadOnlyConnectionString(filePath));
                source.Open();

                using var live = new SqliteConnection(LiveConnectionString);
                live.Open();

                // The backup API overwrites the open database page by page, so the app's own file handle,
                // its journal and any reader stay consistent; nothing has to be closed or swapped on disk.
                source.BackupDatabase(live);
            }
            catch (SqliteException ex)
            {
                throw new InvalidOperationException(
                    AppText.Get("err.db.replaceFailed", ex.Message), ex);
            }
        });

        await RestoreLogosAsync();

        // A file exported by an older version is brought up to the current schema.
        _context.ChangeTracker.Clear();
        await _context.Database.MigrateAsync();

        return safetyCopy;
    }

    // Never reuses a name: two imports within the same second would otherwise write the second safety
    // copy over the first, and undoing an import by importing its safety copy would then overwrite the
    // very file being imported before it is read.
    private string NewSafetyCopyPath()
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var path = Path.Combine(_safetyCopyFolder, $"before-import-{stamp}.db");

        for (var attempt = 2; File.Exists(path); attempt++)
        {
            path = Path.Combine(_safetyCopyFolder, $"before-import-{stamp}-{attempt}.db");
        }

        return path;
    }

    private string LiveConnectionString =>
        _context.Database.GetConnectionString()
        ?? throw new InvalidOperationException("The database connection string is not available.");

    private static string ReadOnlyConnectionString(string path) =>
        new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();

    private void WriteExport(string path)
    {
        try
        {
            CopyLiveDatabaseTo(path);
        }
        catch
        {
            // Half an export must not be mistaken for a backup.
            File.Delete(path);
            throw;
        }
    }

    private void CopyLiveDatabaseTo(string path)
    {
        using var live = new SqliteConnection(LiveConnectionString);
        live.Open();

        var destinationString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();

        using (var destination = new SqliteConnection(destinationString))
        {
            destination.Open();
            live.BackupDatabase(destination);

            // The live database uses a write-ahead log; the copy should be one self-contained file.
            using var command = destination.CreateCommand();
            command.CommandText = "PRAGMA journal_mode = DELETE;";
            command.ExecuteNonQuery();

            AddLogos(destination);
        }
    }

    private void AddLogos(SqliteConnection destination)
    {
        using var transaction = destination.BeginTransaction();

        using (var create = destination.CreateCommand())
        {
            create.CommandText =
                $"DROP TABLE IF EXISTS {LogoTable}; CREATE TABLE {LogoTable} (Name TEXT NOT NULL PRIMARY KEY, Content BLOB NOT NULL);";
            create.ExecuteNonQuery();
        }

        foreach (var file in _logos.ListFiles())
        {
            using var insert = destination.CreateCommand();
            insert.CommandText = $"INSERT INTO {LogoTable} (Name, Content) VALUES ($name, $content);";
            insert.Parameters.AddWithValue("$name", Path.GetFileName(file));
            insert.Parameters.AddWithValue("$content", File.ReadAllBytes(file));
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>
    /// Moves the logos that came in with an import to the logo folder. The data is already replaced by now, so a
    /// logo that cannot be written is logged and does not fail the import.
    /// </summary>
    private async Task RestoreLogosAsync()
    {
        using var live = new SqliteConnection(LiveConnectionString);
        live.Open();

        // A file exported before logos were included.
        if (!HasTable(live, LogoTable))
        {
            return;
        }

        using (var select = live.CreateCommand())
        {
            select.CommandText = $"SELECT Name, Content FROM {LogoTable};";
            using var reader = select.ExecuteReader();

            while (reader.Read())
            {
                var name = reader.GetString(0);

                try
                {
                    if (!await _logos.RestoreAsync(name, reader.GetFieldValue<byte[]>(1)))
                    {
                        _logger.LogWarning("Skipped {Name} from the imported database: it is not a logo.", name);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(ex, "The logo {Name} from the imported database could not be saved.", name);
                }
            }
        }

        using var drop = live.CreateCommand();
        drop.CommandText = $"DROP TABLE {LogoTable};";
        drop.ExecuteNonQuery();
    }

    private static bool HasTable(SqliteConnection connection, string name)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", name);

        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    /// <summary>Rejects anything that is not an intact database written by this app (or an older version of it).</summary>
    private void ValidateImportFile(string filePath)
    {
        try
        {
            using var connection = new SqliteConnection(ReadOnlyConnectionString(filePath));
            connection.Open();

            if (Scalar(connection, "PRAGMA integrity_check;") is not "ok")
            {
                throw new InvalidOperationException(AppText.Get("err.db.damaged"));
            }

            if (!HasTable(connection, "__EFMigrationsHistory"))
            {
                throw new InvalidOperationException(AppText.Get("err.db.foreign"));
            }

            var known = _context.Database.GetMigrations().ToHashSet();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory;";
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                if (!known.Contains(reader.GetString(0)))
                {
                    throw new InvalidOperationException(
                        "The selected database was exported from a newer version of the app. Update the app first.");
                }
            }
        }
        catch (SqliteException)
        {
            throw new InvalidOperationException(AppText.Get("err.db.notSqlite"));
        }
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;

        return command.ExecuteScalar();
    }
}
