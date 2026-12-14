using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace BattleLab.Server;

internal sealed record ArtifactMetadata(Guid Id, string Kind, string Name, string Description,
    string CreatedAt, string UpdatedAt, long Version, Guid? SourceId, long? SourceVersion, string? Engine, string? ContentHash);
internal sealed record Artifact(ArtifactMetadata Metadata, JsonElement? Body, JsonElement? Request, JsonElement? Result);
internal sealed record ArtifactPage(ArtifactMetadata[] Items, int? NextOffset);
internal sealed record ArtifactInput(string Kind, string Name, string? Description, JsonElement? Body, JsonElement? Request);
internal sealed record RunRecord(Artifact Artifact, bool? EngineChanged, bool? ContentChanged);

internal sealed class ArtifactStore
{
    private const string Metadata = """
        id, kind, name, description, created_at, updated_at, version, source_id, source_version, engine, content_hash
        """;
    private const string Columns = Metadata + ", body, request, result";
    private const int BusyTimeoutSeconds = 3;
    private const int SqliteBusy = 5;
    private readonly string connectionString;
    private readonly string workspace;
    private readonly TimeProvider clock;

    public ArtifactStore(IConfiguration configuration, TimeProvider clock)
    {
        this.clock = clock;
        workspace = configuration["BattleLab:Workspace"] ?? "local";
        if (workspace.Length is < 1 or > 64 || workspace.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
            throw new InvalidOperationException("BattleLab:Workspace must be a 1–64 character local identifier.");
        var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BattleLab", "battlelab.sqlite3");
        var path = Path.GetFullPath(configuration["BattleLab:DatabasePath"] ?? fallback);
        var directory = Path.GetDirectoryName(path)!;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        if (!OperatingSystem.IsWindows())
        {
            using var file = new FileStream(path, new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.ReadWrite,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
            });
        }
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path, ForeignKeys = true, DefaultTimeout = BusyTimeoutSeconds
        }.ToString();
    }

    public void Migrate()
    {
        EnsureWal();
        using var connection = Open();
        // Serialize schema inspection with its DDL across processes sharing this file.
        using var transaction = connection.BeginTransaction(deferred: false);
        using var check = Command(connection, transaction, "PRAGMA user_version");
        var version = Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (version is < 0 or > 2) throw new InvalidOperationException($"Unsupported BattleLab database version {version}.");
        if (version == 0)
        {
            using var create = Command(connection, transaction, """
                CREATE TABLE artifact (
                    workspace TEXT NOT NULL, id TEXT NOT NULL, kind TEXT NOT NULL, name TEXT NOT NULL, description TEXT NOT NULL,
                    created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL CHECK(version >= 1),
                    source_id TEXT, source_version INTEGER, body TEXT CHECK(body IS NULL OR json_valid(body)),
                    request TEXT CHECK(request IS NULL OR json_valid(request)), result TEXT CHECK(result IS NULL OR json_valid(result)),
                    PRIMARY KEY(workspace, id),
                    FOREIGN KEY(workspace, source_id) REFERENCES artifact(workspace, id) ON DELETE RESTRICT
                ) STRICT;
                CREATE INDEX artifact_list ON artifact(workspace, created_at DESC, id DESC);
                CREATE INDEX artifact_source ON artifact(workspace, source_id);
                PRAGMA user_version = 1;
                """);
            create.ExecuteNonQuery();
        }
        if (version <= 1)
        {
            using var metadata = Command(connection, transaction, """
                ALTER TABLE artifact ADD COLUMN engine TEXT;
                ALTER TABLE artifact ADD COLUMN content_hash TEXT;
                PRAGMA user_version = 2;
                """);
            metadata.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private void EnsureWal()
    {
        // Changing journal mode needs an exclusive lock on a rollback-journal DB
        // and cannot run inside the schema transaction. Do not negotiate again
        // once the file is in WAL. Dispose a failed attempt (not just its command)
        // so a competing initializer can finish the mode change.
        var startupConnection = new SqliteConnectionStringBuilder(connectionString)
        {
            Pooling = false,
            DefaultTimeout = 1
        }.ToString();
        var budget = TimeSpan.FromSeconds(BusyTimeoutSeconds);
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                using var connection = new SqliteConnection(startupConnection);
                connection.Open();
                using (var read = Command(connection, null, "PRAGMA journal_mode"))
                    if (IsWal(read.ExecuteScalar())) return;
                using var promote = Command(connection, null, "PRAGMA journal_mode = WAL");
                if (!IsWal(promote.ExecuteScalar()))
                    throw new InvalidOperationException("The BattleLab database could not enter WAL journal mode.");
                return;
            }
            catch (SqliteException error) when (error.SqliteErrorCode == SqliteBusy && watch.Elapsed < budget)
            {
                // BUSY can be returned immediately for an unsafe lock upgrade.
                // Stagger retries without modifying the application's command timeout.
                Thread.Sleep(Random.Shared.Next(30, 91));
                if (watch.Elapsed >= budget) throw;
            }
        }

        static bool IsWal(object? mode) => string.Equals(mode as string, "wal", StringComparison.OrdinalIgnoreCase);
    }

    public ArtifactPage List(string? kind, int offset, int limit)
    {
        using var connection = Open();
        using var command = Command(connection, null, $"""
            SELECT {Metadata} FROM artifact WHERE workspace = $workspace AND ($kind IS NULL OR kind = $kind)
            ORDER BY created_at DESC, id DESC LIMIT $limit OFFSET $offset
            """, ("$kind", kind), ("$limit", limit + 1), ("$offset", offset));
        using var reader = command.ExecuteReader();
        var rows = new List<ArtifactMetadata>();
        while (reader.Read()) rows.Add(ReadMetadata(reader));
        return new(rows.Take(limit).ToArray(), rows.Count > limit ? offset + limit : null);
    }

    public Artifact? Get(Guid id)
    {
        using var connection = Open();
        return Get(connection, null, id);
    }

    public Artifact? Create(ArtifactInput input, JsonElement? result, string? engine, string? hash, ArtifactMetadata? source = null)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        if (source is not null && Version(connection, transaction, source.Id) != source.Version) return null;
        var id = Guid.NewGuid();
        var now = clock.GetUtcNow().ToString("O");
        using var command = Command(connection, transaction, $"""
            INSERT INTO artifact(workspace, id, kind, name, description, created_at, updated_at, version,
                                 source_id, source_version, body, request, result, engine, content_hash)
            VALUES($workspace, $id, $kind, $name, $description, $now, $now, 1,
                   $source, $sourceVersion, $body, $request, $result, $engine, $hash)
            RETURNING {Columns}
            """, ("$id", id.ToString()), ("$kind", input.Kind), ("$name", input.Name),
            ("$description", input.Description ?? ""), ("$now", now), ("$source", source?.Id.ToString()),
            ("$sourceVersion", source?.Version), ("$body", input.Body?.GetRawText()), ("$request", input.Request?.GetRawText()),
            ("$result", result?.GetRawText()), ("$engine", engine), ("$hash", hash));
        var created = ReadOne(command)!;
        transaction.Commit();
        return created;
    }

    public (int Status, Artifact? Artifact) Update(Guid id, long expected, ArtifactInput input,
        JsonElement? result, string? engine, string? hash)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var current = Get(connection, transaction, id);
        if (current is null) return (404, null);
        if (current.Metadata.Version != expected) return (412, null);
        if (current.Metadata.Kind != input.Kind || current.Metadata.Kind == "execution") return (409, null);
        using var command = Command(connection, transaction, $"""
            UPDATE artifact SET name = $name, description = $description, updated_at = $now, version = version + 1,
                body = $body, request = $request, result = $result, engine = $engine, content_hash = $hash
            WHERE workspace = $workspace AND id = $id RETURNING {Columns}
            """, ("$id", id.ToString()), ("$name", input.Name), ("$description", input.Description ?? ""),
            ("$now", clock.GetUtcNow().ToString("O")), ("$body", input.Body?.GetRawText()), ("$request", input.Request?.GetRawText()),
            ("$result", result?.GetRawText()), ("$engine", engine), ("$hash", hash));
        var updated = ReadOne(command);
        transaction.Commit();
        return (200, updated);
    }

    public int Delete(Guid id, long expected)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var version = Version(connection, transaction, id);
        if (version is null) return 404;
        if (version != expected) return 412;
        using var command = Command(connection, transaction,
            "DELETE FROM artifact WHERE workspace = $workspace AND id = $id", ("$id", id.ToString()));
        try { command.ExecuteNonQuery(); }
        catch (SqliteException error) when (error.SqliteExtendedErrorCode is 787 or 1811) { return 409; }
        transaction.Commit();
        return 204;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$workspace", workspace);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private long? Version(SqliteConnection connection, SqliteTransaction transaction, Guid id)
    {
        using var command = Command(connection, transaction,
            "SELECT version FROM artifact WHERE workspace = $workspace AND id = $id", ("$id", id.ToString()));
        return command.ExecuteScalar() as long?;
    }

    private Artifact? Get(SqliteConnection connection, SqliteTransaction? transaction, Guid id)
    {
        using var command = Command(connection, transaction,
            $"SELECT {Columns} FROM artifact WHERE workspace = $workspace AND id = $id", ("$id", id.ToString()));
        return ReadOne(command);
    }

    private static Artifact? ReadOne(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        return new(ReadMetadata(reader), Parse(reader, 11), Parse(reader, 12), Parse(reader, 13));
    }

    private static ArtifactMetadata ReadMetadata(SqliteDataReader row) =>
        new(Guid.Parse(row.GetString(0)), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4),
            row.GetString(5), row.GetInt64(6), row.IsDBNull(7) ? null : Guid.Parse(row.GetString(7)),
            row.IsDBNull(8) ? null : row.GetInt64(8), row.IsDBNull(9) ? null : row.GetString(9),
            row.IsDBNull(10) ? null : row.GetString(10));

    private static JsonElement? Parse(SqliteDataReader row, int ordinal)
    {
        if (row.IsDBNull(ordinal)) return null;
        using var json = JsonDocument.Parse(row.GetString(ordinal));
        return json.RootElement.Clone();
    }
}
