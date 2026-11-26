using System.Text;
using Microsoft.Data.Sqlite;
using Windows.Storage;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Stores compass and radiosonde readings in a local SQLite database under the app's local folder.
/// </summary>
public sealed class DatabaseService
{
    public const string DatabaseFileName = "compasstracker.db";

    private readonly string _connectionString;

    public DatabaseService(string? databasePath = null, bool pooling = true)
    {
        DatabasePath = databasePath
            ?? Path.Combine(ApplicationData.Current.LocalFolder.Path, DatabaseFileName);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true,
            Pooling = pooling
        }.ToString();
    }

    /// <summary>
    /// Full path to the database file.
    /// </summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Creates the database file and schema if they do not exist yet.
    /// Safe to call more than once.
    /// </summary>
    public async Task InitializeAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE IF NOT EXISTS CompassReadings (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                HeadingDegrees REAL NOT NULL,
                RecordedAtUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_CompassReadings_RecordedAtUtc
                ON CompassReadings (RecordedAtUtc);

            CREATE TABLE IF NOT EXISTS RadiosondeReadings (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                RadiosondeId TEXT NOT NULL,
                Recovery INTEGER NULL,
                Lat REAL NULL,
                Lon REAL NULL,
                Alt REAL NULL,
                TimeReceived TEXT NULL,
                LosLat REAL NULL,
                LosLon REAL NULL,
                LosAlt REAL NULL,
                VelH REAL NULL,
                VelV REAL NULL,
                Type TEXT NULL,
                RecoveredBy TEXT NULL,
                Notes TEXT NULL,
                Favorites INTEGER NOT NULL DEFAULT 0,
                MarkDelete INTEGER NOT NULL DEFAULT 0,
                ImportedAtUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_RadiosondeReadings_RadiosondeId
                ON RadiosondeReadings (RadiosondeId);

            CREATE INDEX IF NOT EXISTS IX_RadiosondeReadings_TimeReceived
                ON RadiosondeReadings (TimeReceived);

            CREATE TABLE IF NOT EXISTS Geofences (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS GeofenceVertices (
                GeofenceId INTEGER NOT NULL REFERENCES Geofences (Id) ON DELETE CASCADE,
                Sequence INTEGER NOT NULL,
                Lat REAL NOT NULL,
                Lon REAL NOT NULL,
                PRIMARY KEY (GeofenceId, Sequence)
            );

            CREATE INDEX IF NOT EXISTS IX_GeofenceVertices_GeofenceId
                ON GeofenceVertices (GeofenceId);
            """;

        await command.ExecuteNonQueryAsync();
        await EnsureRadiosondeColumnAsync(connection, "RecoveredBy", "TEXT NULL");
        await EnsureRadiosondeColumnAsync(connection, "Notes", "TEXT NULL");
    }

    private static async Task EnsureRadiosondeColumnAsync(
        SqliteConnection connection, string columnName, string definition)
    {
        try
        {
            var command = connection.CreateCommand();
            command.CommandText = $"ALTER TABLE RadiosondeReadings ADD COLUMN {columnName} {definition};";
            await command.ExecuteNonQueryAsync();
        }
        catch (SqliteException ex) when (ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase))
        {
            // Column already exists.
        }
    }

    /// <summary>
    /// Saves a compass reading and returns its new row id.
    /// </summary>
    public async Task<long> AddReadingAsync(double headingDegrees, DateTimeOffset recordedAt)
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO CompassReadings (HeadingDegrees, RecordedAtUtc)
            VALUES ($heading, $recordedAt);

            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$heading", headingDegrees);
        command.Parameters.AddWithValue("$recordedAt", recordedAt.UtcDateTime.ToString("O"));

        var result = await command.ExecuteScalarAsync();
        return (long)(result ?? 0L);
    }

    /// <summary>
    /// Returns the most recent readings, newest first.
    /// </summary>
    public async Task<IReadOnlyList<CompassReading>> GetReadingsAsync(int limit = 100)
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Id, HeadingDegrees, RecordedAtUtc
            FROM CompassReadings
            ORDER BY RecordedAtUtc DESC
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);

        var readings = new List<CompassReading>();
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            readings.Add(new CompassReading(
                reader.GetInt64(0),
                reader.GetDouble(1),
                DateTimeOffset.Parse(reader.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind)));
        }

        return readings;
    }

    /// <summary>
    /// Deletes every stored reading.
    /// </summary>
    public async Task ClearReadingsAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM CompassReadings;";
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Deletes every stored radiosonde row. Geofences and other data are kept.
    /// </summary>
    public async Task ClearRadiosondeReadingsAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM RadiosondeReadings;";
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Rebuilds the database file to reclaim space freed by earlier deletes
    /// (SQLite VACUUM).
    /// </summary>
    public async Task CompactAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText = "VACUUM;";
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Inserts imported radiosonde rows in a single transaction.
    /// </summary>
    public async Task<int> AddRadiosondeReadingsAsync(IReadOnlyList<RadiosondeReading> readings)
    {
        if (readings.Count == 0)
        {
            return 0;
        }

        await using var connection = await OpenConnectionAsync();
        using var transaction = connection.BeginTransaction();

        await InsertRadiosondeReadingsAsync(connection, transaction, readings);

        transaction.Commit();
        return readings.Count;
    }

    /// <summary>
    /// Appends imported readings by sonde id. A reading that is new is inserted;
    /// one whose received time is newer than the stored row replaces every row
    /// for that sonde id. When times match, Recovery=true wins; when the time and
    /// Recovery also match, the stored row is kept unless
    /// <paramref name="preferIncomingOnExactTie"/> is true. When
    /// <paramref name="collapseExistingDuplicates"/> is true, extra stored rows
    /// for the same sonde id are removed even when the incoming row loses.
    /// All decisions and writes happen in one transaction.
    /// </summary>
    public async Task<RadiosondeMergeResult> MergeRadiosondeReadingsAsync(
        IReadOnlyList<RadiosondeReading> readings,
        bool preferIncomingOnExactTie = false,
        bool collapseExistingDuplicates = false)
    {
        ArgumentNullException.ThrowIfNull(readings);

        var incoming = DatabaseOperations.DedupeIncomingBySondeId(readings);
        if (incoming.Count == 0)
        {
            return new RadiosondeMergeResult(0, 0, 0);
        }

        await using var connection = await OpenConnectionAsync();
        using var transaction = connection.BeginTransaction();

        var findCommand = connection.CreateCommand();
        findCommand.Transaction = transaction;
        findCommand.CommandText =
            "SELECT Id, TimeReceived, Recovery FROM RadiosondeReadings WHERE RadiosondeId = $id;";
        var findId = findCommand.Parameters.Add("$id", SqliteType.Text);

        var deleteCommand = connection.CreateCommand();
        deleteCommand.Transaction = transaction;
        deleteCommand.CommandText =
            "DELETE FROM RadiosondeReadings WHERE RadiosondeId = $id;";
        var deleteId = deleteCommand.Parameters.Add("$id", SqliteType.Text);

        var deleteDuplicateCommand = connection.CreateCommand();
        deleteDuplicateCommand.Transaction = transaction;
        deleteDuplicateCommand.CommandText =
            "DELETE FROM RadiosondeReadings WHERE RadiosondeId = $id AND Id != $keepId;";
        var deleteDuplicateId = deleteDuplicateCommand.Parameters.Add("$id", SqliteType.Text);
        var keepRowId = deleteDuplicateCommand.Parameters.Add("$keepId", SqliteType.Integer);

        var added = 0;
        var updated = 0;
        var unchanged = 0;
        var duplicatesRemoved = 0;

        foreach (var reading in incoming)
        {
            findId.Value = reading.RadiosondeId;
            var rowCount = 0;
            long? storedId = null;
            DateTimeOffset? storedTime = null;
            bool? storedRecovery = null;

            await using (var reader = await findCommand.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    rowCount++;
                    var id = reader.GetInt64(0);
                    var time = GetNullableTimestamp(reader, 1);
                    var recovery = GetNullableBool(reader, 2);
                    if (rowCount == 1 || ShouldPreferIncoming(
                            storedTime, storedRecovery, time, recovery, preferIncomingOnExactTie))
                    {
                        // Track the best existing row: the one we would keep if no
                        // incoming row replaced this sonde.
                        storedId = id;
                        storedTime = time;
                        storedRecovery = recovery;
                    }
                }
            }

            if (rowCount > 0 && !ShouldPreferIncoming(
                    storedTime, storedRecovery, reading.TimeReceived, reading.Recovery, preferIncomingOnExactTie))
            {
                unchanged++;
                if (collapseExistingDuplicates && rowCount > 1 && storedId is not null)
                {
                    deleteDuplicateId.Value = reading.RadiosondeId;
                    keepRowId.Value = storedId.Value;
                    duplicatesRemoved += await deleteDuplicateCommand.ExecuteNonQueryAsync();
                }

                continue;
            }

            if (rowCount > 0)
            {
                deleteId.Value = reading.RadiosondeId;
                await deleteCommand.ExecuteNonQueryAsync();
                updated++;
            }
            else
            {
                added++;
            }

            await InsertRadiosondeReadingsAsync(connection, transaction, new[] { reading });
        }

        transaction.Commit();
        return new RadiosondeMergeResult(added, updated, unchanged, duplicatesRemoved);
    }

    /// <summary>
    /// Deletes every stored radiosonde row and inserts the supplied rows in a
    /// single transaction, so a failure leaves the previous data untouched.
    /// </summary>
    public async Task<int> ReplaceRadiosondeReadingsAsync(IReadOnlyList<RadiosondeReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);

        await using var connection = await OpenConnectionAsync();
        using var transaction = connection.BeginTransaction();

        var deleteCommand = connection.CreateCommand();
        deleteCommand.Transaction = transaction;
        deleteCommand.CommandText = "DELETE FROM RadiosondeReadings;";
        await deleteCommand.ExecuteNonQueryAsync();

        await InsertRadiosondeReadingsAsync(connection, transaction, readings);

        transaction.Commit();
        return readings.Count;
    }

    /// <summary>
    /// Exchanges every RadiosondeReadings row between two database files in a
    /// single transaction, so either both databases are swapped or neither is.
    /// Row ids and all other column values travel with the rows; other tables
    /// are left untouched.
    /// </summary>
    public static async Task<(int FirstCount, int SecondCount)> ExchangeRadiosondeReadingsAsync(
        DatabaseService first,
        DatabaseService second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (string.Equals(first.DatabasePath, second.DatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The two databases must be different files.", nameof(second));
        }

        await using var connection = await first.OpenConnectionAsync();

        var attach = connection.CreateCommand();
        attach.CommandText = "ATTACH DATABASE $otherPath AS exchange_other;";
        attach.Parameters.AddWithValue("$otherPath", second.DatabasePath);
        await attach.ExecuteNonQueryAsync();

        try
        {
            using var transaction = connection.BeginTransaction();

            var firstCountCommand = connection.CreateCommand();
            firstCountCommand.Transaction = transaction;
            firstCountCommand.CommandText = "SELECT COUNT(*) FROM main.RadiosondeReadings;";
            var firstCount = (long)(await firstCountCommand.ExecuteScalarAsync() ?? 0L);

            var secondCountCommand = connection.CreateCommand();
            secondCountCommand.Transaction = transaction;
            secondCountCommand.CommandText = "SELECT COUNT(*) FROM exchange_other.RadiosondeReadings;";
            var secondCount = (long)(await secondCountCommand.ExecuteScalarAsync() ?? 0L);

            await ExecuteInTransactionAsync(
                connection,
                transaction,
                "DROP TABLE IF EXISTS temp.ExchangeBackup;");
            await ExecuteInTransactionAsync(
                connection,
                transaction,
                "CREATE TEMP TABLE ExchangeBackup AS SELECT * FROM main.RadiosondeReadings;");
            await ExecuteInTransactionAsync(
                connection,
                transaction,
                "DELETE FROM main.RadiosondeReadings;");
            await ExecuteInTransactionAsync(
                connection,
                transaction,
                "INSERT INTO main.RadiosondeReadings SELECT * FROM exchange_other.RadiosondeReadings;");
            await ExecuteInTransactionAsync(
                connection,
                transaction,
                "DELETE FROM exchange_other.RadiosondeReadings;");
            await ExecuteInTransactionAsync(
                connection,
                transaction,
                "INSERT INTO exchange_other.RadiosondeReadings SELECT * FROM temp.ExchangeBackup;");
            await ExecuteInTransactionAsync(
                connection,
                transaction,
                "DROP TABLE temp.ExchangeBackup;");

            transaction.Commit();
            return ((int)firstCount, (int)secondCount);
        }
        finally
        {
            try
            {
                var detach = connection.CreateCommand();
                detach.CommandText = "DETACH DATABASE exchange_other;";
                await detach.ExecuteNonQueryAsync();
            }
            catch (SqliteException)
            {
                // The connection is about to close; a failed detach is harmless.
            }
        }
    }

    private static async Task ExecuteInTransactionAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task InsertRadiosondeReadingsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<RadiosondeReading> readings)
    {
        if (readings.Count == 0)
        {
            return;
        }

        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO RadiosondeReadings (
                RadiosondeId, Recovery, Lat, Lon, Alt, TimeReceived,
                LosLat, LosLon, LosAlt, VelH, VelV, Type, RecoveredBy, Notes, Favorites, MarkDelete, ImportedAtUtc)
            VALUES (
                $id, $recovery, $lat, $lon, $alt, $timeReceived,
                $losLat, $losLon, $losAlt, $velH, $velV, $type, $recoveredBy, $notes, $favorites, $markDelete, $importedAt);
            """;

        var id = command.Parameters.Add("$id", SqliteType.Text);
        var recovery = command.Parameters.Add("$recovery", SqliteType.Integer);
        var lat = command.Parameters.Add("$lat", SqliteType.Real);
        var lon = command.Parameters.Add("$lon", SqliteType.Real);
        var alt = command.Parameters.Add("$alt", SqliteType.Real);
        var timeReceived = command.Parameters.Add("$timeReceived", SqliteType.Text);
        var losLat = command.Parameters.Add("$losLat", SqliteType.Real);
        var losLon = command.Parameters.Add("$losLon", SqliteType.Real);
        var losAlt = command.Parameters.Add("$losAlt", SqliteType.Real);
        var velH = command.Parameters.Add("$velH", SqliteType.Real);
        var velV = command.Parameters.Add("$velV", SqliteType.Real);
        var type = command.Parameters.Add("$type", SqliteType.Text);
        var recoveredBy = command.Parameters.Add("$recoveredBy", SqliteType.Text);
        var notes = command.Parameters.Add("$notes", SqliteType.Text);
        var favorites = command.Parameters.Add("$favorites", SqliteType.Integer);
        var markDelete = command.Parameters.Add("$markDelete", SqliteType.Integer);
        var importedAt = command.Parameters.Add("$importedAt", SqliteType.Text);

        var importTimestamp = DateTimeOffset.UtcNow.ToString("O");

        foreach (var reading in readings)
        {
            id.Value = reading.RadiosondeId;
            recovery.Value = (object?)ToDb(reading.Recovery) ?? DBNull.Value;
            lat.Value = (object?)reading.Lat ?? DBNull.Value;
            lon.Value = (object?)reading.Lon ?? DBNull.Value;
            alt.Value = (object?)reading.Alt ?? DBNull.Value;
            timeReceived.Value = (object?)reading.TimeReceived?.UtcDateTime.ToString("O") ?? DBNull.Value;
            losLat.Value = (object?)reading.LosLat ?? DBNull.Value;
            losLon.Value = (object?)reading.LosLon ?? DBNull.Value;
            losAlt.Value = (object?)reading.LosAlt ?? DBNull.Value;
            velH.Value = (object?)reading.VelH ?? DBNull.Value;
            velV.Value = (object?)reading.VelV ?? DBNull.Value;
            type.Value = (object?)reading.Type ?? DBNull.Value;
            recoveredBy.Value = (object?)reading.RecoveredBy ?? DBNull.Value;
            notes.Value = (object?)reading.Notes ?? DBNull.Value;
            favorites.Value = reading.Favorites ? 1L : 0L;
            markDelete.Value = reading.MarkDelete ? 1L : 0L;
            importedAt.Value = importTimestamp;

            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>
    /// Returns how many radiosonde rows are currently stored.
    /// </summary>
    public async Task<long> GetRadiosondeReadingCountAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM RadiosondeReadings;";

        var result = await command.ExecuteScalarAsync();
        return (long)(result ?? 0L);
    }

    /// <summary>
    /// Returns the oldest and newest received timestamps among the stored
    /// radiosonde rows, so callers can show how fresh the data is. Both are
    /// null when no row has a received time. Stored values are ISO-8601 UTC
    /// text, so MIN/MAX order them chronologically.
    /// </summary>
    public async Task<(DateTimeOffset? Oldest, DateTimeOffset? Newest)> GetRadiosondeReadingTimeRangeAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT MIN(TimeReceived), MAX(TimeReceived)
            FROM RadiosondeReadings
            WHERE TimeReceived IS NOT NULL;
            """;

        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return (null, null);
        }

        return (GetNullableTimestamp(reader, 0), GetNullableTimestamp(reader, 1));
    }

    /// <summary>
    /// Returns stored radiosonde rows, newest first, optionally limited by a
    /// spatial filter (radius or geofence) and row detail filters such as AGL,
    /// landing altitude, max distance, received date, sonde id pattern,
    /// favorites, mark-for-deletion, and recovery state.
    /// </summary>
    public async Task<IReadOnlyList<StoredRadiosondeReading>> GetRadiosondeReadingsAsync(
        int limit = 1000,
        ReadingFilter? filter = null)
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        var conditions = new List<string>();
        AddFilterConditions(command, conditions, filter);

        var sql = new StringBuilder();
        sql.AppendLine("SELECT Id, RadiosondeId, Recovery, Lat, Lon, Alt, TimeReceived,");
        sql.AppendLine("       LosLat, LosLon, LosAlt, VelH, VelV, Type, RecoveredBy, Notes, Favorites, MarkDelete");
        sql.AppendLine("FROM RadiosondeReadings");

        if (conditions.Count > 0)
        {
            sql.AppendLine("WHERE " + string.Join(Environment.NewLine + "  AND ", conditions));
        }

        sql.AppendLine("ORDER BY Id DESC");

        if (filter is null)
        {
            sql.AppendLine("LIMIT $limit");
            command.Parameters.AddWithValue("$limit", limit);
        }

        command.CommandText = sql.ToString();

        var readings = new List<StoredRadiosondeReading>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                readings.Add(ReadStoredRow(reader));
            }
        }

        if (filter is null)
        {
            return readings;
        }

        return readings
            .Where(filter.Matches)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// Adds the SQL-side part of a filter to a command. The remaining exact
    /// checks are applied by <see cref="ReadingFilter.Matches(string, double?, double?)"/>.
    /// Shared by row queries and bulk flag updates so they select the same rows.
    /// </summary>
    private static void AddFilterConditions(
        SqliteCommand command,
        List<string> conditions,
        ReadingFilter? filter)
    {
        if (filter?.Spatial is { } spatial && spatial.GetPreFilterBounds() is { } bounds)
        {
            conditions.Add("Lat IS NOT NULL AND Lon IS NOT NULL");
            conditions.Add("Lat BETWEEN $minLat AND $maxLat");
            conditions.Add("Lon BETWEEN $minLon AND $maxLon");
            command.Parameters.AddWithValue("$minLat", bounds.MinLat);
            command.Parameters.AddWithValue("$maxLat", bounds.MaxLat);
            command.Parameters.AddWithValue("$minLon", bounds.MinLon);
            command.Parameters.AddWithValue("$maxLon", bounds.MaxLon);
        }

        if (filter?.GetMaxDistanceBounds() is { } distanceBounds)
        {
            conditions.Add("Lat IS NOT NULL AND Lon IS NOT NULL");
            conditions.Add("Lat BETWEEN $distanceMinLat AND $distanceMaxLat");
            conditions.Add("Lon BETWEEN $distanceMinLon AND $distanceMaxLon");
            command.Parameters.AddWithValue("$distanceMinLat", distanceBounds.MinLat);
            command.Parameters.AddWithValue("$distanceMaxLat", distanceBounds.MaxLat);
            command.Parameters.AddWithValue("$distanceMinLon", distanceBounds.MinLon);
            command.Parameters.AddWithValue("$distanceMaxLon", distanceBounds.MaxLon);
        }

        if (filter?.MaxAglFeet is { } maxAgl)
        {
            conditions.Add("LosAlt IS NOT NULL AND Alt IS NOT NULL");
            conditions.Add("(LosAlt - Alt) <= $maxAgl");
            command.Parameters.AddWithValue("$maxAgl", maxAgl);
        }

        if (filter?.MaxAltFeet is { } maxAlt)
        {
            conditions.Add("Alt IS NOT NULL");
            conditions.Add("Alt <= $maxAlt");
            command.Parameters.AddWithValue("$maxAlt", maxAlt);
        }

        if (filter?.StartUtc is { } startUtc)
        {
            conditions.Add("TimeReceived IS NOT NULL");
            conditions.Add("TimeReceived >= $startUtc");
            command.Parameters.AddWithValue("$startUtc", startUtc.UtcDateTime.ToString("O"));
        }

        if (filter?.EndUtcExclusive is { } endUtc)
        {
            conditions.Add("TimeReceived IS NOT NULL");
            conditions.Add("TimeReceived < $endUtc");
            command.Parameters.AddWithValue("$endUtc", endUtc.UtcDateTime.ToString("O"));
        }

        if (filter?.ExcludeRecovered == true)
        {
            conditions.Add("(Recovery IS NULL OR Recovery = 0)");
        }

        if (filter?.FavoritesOnly == true)
        {
            conditions.Add("Favorites = 1");
        }

        if (filter?.MarkDeleteOnly == true)
        {
            conditions.Add("MarkDelete = 1");
        }

        if (filter is not null && !string.IsNullOrWhiteSpace(filter.SondeIdPattern))
        {
            conditions.Add("RadiosondeId LIKE $sondePattern ESCAPE '\\'");
            command.Parameters.AddWithValue(
                "$sondePattern",
                SondeIdPatternMatcher.ToSqlLikePattern(filter.SondeIdPattern));
        }
    }

    /// <summary>
    /// Returns all saved geofences ordered by name, with their vertex counts.
    /// </summary>
    public async Task<IReadOnlyList<GeofenceSummary>> GetGeofencesAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT g.Id, g.Name, g.UpdatedAtUtc, COUNT(v.Sequence)
            FROM Geofences g
            LEFT JOIN GeofenceVertices v ON v.GeofenceId = g.Id
            GROUP BY g.Id, g.Name, g.UpdatedAtUtc
            ORDER BY g.Name COLLATE NOCASE;
            """;

        var summaries = new List<GeofenceSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            summaries.Add(new GeofenceSummary(
                reader.GetInt64(0),
                reader.GetString(1),
                (int)reader.GetInt64(3),
                DateTimeOffset.Parse(
                    reader.GetString(2),
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind)));
        }

        return summaries;
    }

    /// <summary>
    /// Loads one geofence with its vertices in order, or null when it no longer exists.
    /// </summary>
    public async Task<GeofenceFilter?> GetGeofenceAsync(long id)
    {
        await using var connection = await OpenConnectionAsync();

        var nameCommand = connection.CreateCommand();
        nameCommand.CommandText = "SELECT Name FROM Geofences WHERE Id = $id;";
        nameCommand.Parameters.AddWithValue("$id", id);

        var name = await nameCommand.ExecuteScalarAsync() as string;
        if (name is null)
        {
            return null;
        }

        var vertexCommand = connection.CreateCommand();
        vertexCommand.CommandText =
            """
            SELECT Lat, Lon
            FROM GeofenceVertices
            WHERE GeofenceId = $id
            ORDER BY Sequence;
            """;
        vertexCommand.Parameters.AddWithValue("$id", id);

        var vertices = new List<GeoPoint>();
        await using var reader = await vertexCommand.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            vertices.Add(new GeoPoint(reader.GetDouble(0), reader.GetDouble(1)));
        }

        return new GeofenceFilter(id, name, vertices);
    }

    /// <summary>
    /// Inserts a new geofence or replaces an existing one, including its vertices,
    /// in a single transaction. Returns the geofence id.
    /// </summary>
    /// <exception cref="GeofenceNameConflictException">
    /// Another geofence already uses the same name (case-insensitive).
    /// </exception>
    public async Task<long> SaveGeofenceAsync(
        string name,
        IReadOnlyList<GeoPoint> vertices,
        long? id = null)
    {
        await using var connection = await OpenConnectionAsync();
        using var transaction = connection.BeginTransaction();

        var duplicateCommand = connection.CreateCommand();
        duplicateCommand.Transaction = transaction;
        duplicateCommand.CommandText = id is null
            ? "SELECT COUNT(*) FROM Geofences WHERE Name = $name COLLATE NOCASE;"
            : "SELECT COUNT(*) FROM Geofences WHERE Name = $name COLLATE NOCASE AND Id <> $id;";
        duplicateCommand.Parameters.AddWithValue("$name", name);
        if (id is not null)
        {
            duplicateCommand.Parameters.AddWithValue("$id", id.Value);
        }

        var duplicateCount = (long)(await duplicateCommand.ExecuteScalarAsync() ?? 0L);
        if (duplicateCount > 0)
        {
            throw new GeofenceNameConflictException(
                $"A geofence named \"{name}\" already exists. Choose another name.");
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        long geofenceId;

        if (id is null)
        {
            var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText =
                """
                INSERT INTO Geofences (Name, CreatedAtUtc, UpdatedAtUtc)
                VALUES ($name, $now, $now);

                SELECT last_insert_rowid();
                """;
            insertCommand.Parameters.AddWithValue("$name", name);
            insertCommand.Parameters.AddWithValue("$now", now);

            geofenceId = (long)(await insertCommand.ExecuteScalarAsync() ?? 0L);
        }
        else
        {
            geofenceId = id.Value;

            var updateCommand = connection.CreateCommand();
            updateCommand.Transaction = transaction;
            updateCommand.CommandText =
                """
                UPDATE Geofences
                SET Name = $name, UpdatedAtUtc = $now
                WHERE Id = $id;
                """;
            updateCommand.Parameters.AddWithValue("$name", name);
            updateCommand.Parameters.AddWithValue("$now", now);
            updateCommand.Parameters.AddWithValue("$id", geofenceId);

            if (await updateCommand.ExecuteNonQueryAsync() == 0)
            {
                throw new KeyNotFoundException($"Geofence {geofenceId} no longer exists.");
            }

            var deleteCommand = connection.CreateCommand();
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = "DELETE FROM GeofenceVertices WHERE GeofenceId = $id;";
            deleteCommand.Parameters.AddWithValue("$id", geofenceId);
            await deleteCommand.ExecuteNonQueryAsync();
        }

        var vertexCommand = connection.CreateCommand();
        vertexCommand.Transaction = transaction;
        vertexCommand.CommandText =
            """
            INSERT INTO GeofenceVertices (GeofenceId, Sequence, Lat, Lon)
            VALUES ($id, $sequence, $lat, $lon);
            """;
        vertexCommand.Parameters.AddWithValue("$id", geofenceId);

        var sequenceParameter = vertexCommand.Parameters.Add("$sequence", SqliteType.Integer);
        var latParameter = vertexCommand.Parameters.Add("$lat", SqliteType.Real);
        var lonParameter = vertexCommand.Parameters.Add("$lon", SqliteType.Real);

        for (var i = 0; i < vertices.Count; i++)
        {
            sequenceParameter.Value = i;
            latParameter.Value = vertices[i].Latitude;
            lonParameter.Value = vertices[i].Longitude;
            await vertexCommand.ExecuteNonQueryAsync();
        }

        transaction.Commit();
        return geofenceId;
    }

    /// <summary>
    /// Deletes a geofence and its vertices. Returns false when it was already gone.
    /// </summary>
    public async Task<bool> DeleteGeofenceAsync(long id)
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Geofences WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);

        return await command.ExecuteNonQueryAsync() > 0;
    }

    /// <summary>
    /// Returns the distinct sonde ids stored, used to keep an append from
    /// introducing duplicate sonde ids.
    /// </summary>
    public async Task<IReadOnlySet<string>> GetRadiosondeIdsAsync()
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();
        command.CommandText = "SELECT DISTINCT RadiosondeId FROM RadiosondeReadings;";

        var ids = new HashSet<string>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
    }

    /// <summary>
    /// Deletes every radiosonde row whose sonde id is in the supplied set and
    /// returns the number of rows removed. Ids are chunked so the statement
    /// stays within SQLite's parameter limit.
    /// </summary>
    public async Task<int> DeleteRadiosondeReadingsBySondeIdsAsync(
        IReadOnlyCollection<string> sondeIds)
    {
        if (sondeIds.Count == 0)
        {
            return 0;
        }

        await using var connection = await OpenConnectionAsync();
        using var transaction = connection.BeginTransaction();

        const int chunkSize = 400;
        var deleted = 0;
        var chunk = new List<string>(chunkSize);

        foreach (var id in sondeIds)
        {
            chunk.Add(id);
            if (chunk.Count == chunkSize)
            {
                deleted += await DeleteSondeIdChunkAsync(connection, transaction, chunk);
                chunk.Clear();
            }
        }

        if (chunk.Count > 0)
        {
            deleted += await DeleteSondeIdChunkAsync(connection, transaction, chunk);
        }

        transaction.Commit();
        return deleted;
    }

    /// <summary>
    /// Deletes radiosonde rows with the supplied database ids and returns the
    /// number removed. Ids are chunked so the statement stays within SQLite's
    /// parameter limit.
    /// </summary>
    public async Task<int> DeleteRadiosondeReadingsByIdsAsync(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0)
        {
            return 0;
        }

        await using var connection = await OpenConnectionAsync();
        using var transaction = connection.BeginTransaction();

        const int chunkSize = 400;
        var deleted = 0;
        var chunk = new List<long>(chunkSize);

        foreach (var id in ids)
        {
            chunk.Add(id);
            if (chunk.Count == chunkSize)
            {
                deleted += await DeleteRowIdChunkAsync(connection, transaction, chunk);
                chunk.Clear();
            }
        }

        if (chunk.Count > 0)
        {
            deleted += await DeleteRowIdChunkAsync(connection, transaction, chunk);
        }

        transaction.Commit();
        return deleted;
    }

    private static async Task<int> DeleteRowIdChunkAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<long> ids)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;

        var names = new StringBuilder();
        for (var i = 0; i < ids.Count; i++)
        {
            if (i > 0)
            {
                names.Append(", ");
            }

            var parameter = $"$id{i}";
            names.Append(parameter);
            command.Parameters.AddWithValue(parameter, ids[i]);
        }

        command.CommandText = $"DELETE FROM RadiosondeReadings WHERE Id IN ({names});";
        return await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> DeleteSondeIdChunkAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<string> ids)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;

        var names = new StringBuilder();
        for (var i = 0; i < ids.Count; i++)
        {
            if (i > 0)
            {
                names.Append(", ");
            }

            var parameter = $"$id{i}";
            names.Append(parameter);
            command.Parameters.AddWithValue(parameter, ids[i]);
        }

        command.CommandText = $"DELETE FROM RadiosondeReadings WHERE RadiosondeId IN ({names});";
        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Sets Favorites = 1 for the supplied row ids and returns the number of
    /// rows changed. Ids are chunked to stay within SQLite's parameter limit.
    /// </summary>
    public Task<int> SetRadiosondeFavoritesAsync(IReadOnlyCollection<long> ids) =>
        SetRadiosondeFlagAsync(ids, "Favorites", true);

    /// <summary>
    /// Sets MarkDelete = 1 for the supplied row ids and returns the number of
    /// rows changed. Ids are chunked to stay within SQLite's parameter limit.
    /// </summary>
    public Task<int> SetRadiosondeMarkDeleteAsync(IReadOnlyCollection<long> ids) =>
        SetRadiosondeFlagAsync(ids, "MarkDelete", true);

    /// <summary>
    /// Sets Favorites = 0 for the supplied row ids.
    /// </summary>
    public Task<int> ClearRadiosondeFavoritesByIdsAsync(IReadOnlyCollection<long> ids) =>
        SetRadiosondeFlagAsync(ids, "Favorites", false);

    /// <summary>
    /// Sets MarkDelete = 0 for the supplied row ids.
    /// </summary>
    public Task<int> ClearRadiosondeMarkDeleteByIdsAsync(IReadOnlyCollection<long> ids) =>
        SetRadiosondeFlagAsync(ids, "MarkDelete", false);

    /// <summary>
    /// Clears Favorites for every row matching the filter, or for the whole
    /// table when no filter is applied. This includes rows beyond the display
    /// limit, so an unfiltered clear affects the entire database.
    /// </summary>
    public Task<int> ClearRadiosondeFavoritesForFilterAsync(ReadingFilter? filter) =>
        ClearRadiosondeFlagForFilterAsync(filter, "Favorites");

    /// <summary>
    /// Clears MarkDelete for every row matching the filter, or for the whole
    /// table when no filter is applied.
    /// </summary>
    public Task<int> ClearRadiosondeMarkDeleteForFilterAsync(ReadingFilter? filter) =>
        ClearRadiosondeFlagForFilterAsync(filter, "MarkDelete");

    private async Task<int> ClearRadiosondeFlagForFilterAsync(ReadingFilter? filter, string column)
    {
        var ids = new List<long>();

        await using (var connection = await OpenConnectionAsync())
        {
            var command = connection.CreateCommand();
            var conditions = new List<string>();
            AddFilterConditions(command, conditions, filter);

            var sql = new StringBuilder();
            sql.AppendLine("SELECT Id, RadiosondeId, Lat, Lon FROM RadiosondeReadings");
            if (conditions.Count > 0)
            {
                sql.AppendLine("WHERE " + string.Join(Environment.NewLine + "  AND ", conditions));
            }

            command.CommandText = sql.ToString();

            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var sondeId = reader.GetString(1);
                var lat = GetNullableDouble(reader, 2);
                var lon = GetNullableDouble(reader, 3);
                if (filter is null || filter.Matches(sondeId, lat, lon))
                {
                    ids.Add(reader.GetInt64(0));
                }
            }
        }

        return await SetRadiosondeFlagAsync(ids, column, false);
    }

    private async Task<int> SetRadiosondeFlagAsync(
        IReadOnlyCollection<long> ids,
        string column,
        bool value)
    {
        if (ids.Count == 0)
        {
            return 0;
        }

        await using var connection = await OpenConnectionAsync();
        using var transaction = connection.BeginTransaction();

        const int chunkSize = 400;
        var changed = 0;
        var chunk = new List<long>(chunkSize);

        foreach (var id in ids)
        {
            chunk.Add(id);
            if (chunk.Count == chunkSize)
            {
                changed += await SetFlagChunkAsync(connection, transaction, chunk, column, value);
                chunk.Clear();
            }
        }

        if (chunk.Count > 0)
        {
            changed += await SetFlagChunkAsync(connection, transaction, chunk, column, value);
        }

        transaction.Commit();
        return changed;
    }

    private static async Task<int> SetFlagChunkAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<long> ids,
        string column,
        bool value)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;

        var names = new StringBuilder();
        for (var i = 0; i < ids.Count; i++)
        {
            if (i > 0)
            {
                names.Append(", ");
            }

            var parameter = $"$id{i}";
            names.Append(parameter);
            command.Parameters.AddWithValue(parameter, ids[i]);
        }

        // Column name is a fixed literal from the calling method, never user input.
        command.CommandText =
            $"UPDATE RadiosondeReadings SET {column} = {(value ? 1 : 0)} WHERE Id IN ({names});";
        return await command.ExecuteNonQueryAsync();
    }

    private static StoredRadiosondeReading ReadStoredRow(SqliteDataReader reader) =>
        new(
            reader.GetInt64(0),
            reader.GetString(1),
            GetNullableBool(reader, 2),
            GetNullableDouble(reader, 3),
            GetNullableDouble(reader, 4),
            GetNullableDouble(reader, 5),
            GetNullableTimestamp(reader, 6),
            GetNullableDouble(reader, 7),
            GetNullableDouble(reader, 8),
            GetNullableDouble(reader, 9),
            GetNullableDouble(reader, 10),
            GetNullableDouble(reader, 11),
            reader.IsDBNull(12) ? null : reader.GetString(12),
            reader.IsDBNull(13) ? null : reader.GetString(13),
            reader.IsDBNull(14) ? null : reader.GetString(14),
            reader.GetInt64(15) != 0,
            reader.GetInt64(16) != 0);


    private static bool IsNewer(DateTimeOffset? candidate, DateTimeOffset? current) =>
        candidate is not null && (current is null || candidate > current);

    /// <summary>
    /// Returns true when the incoming row should replace the existing one for the
    /// same radiosonde id: newer datetime wins; if datetimes are identical,
    /// Recovery=true wins; if datetime and Recovery are the same, keep existing
    /// unless <paramref name="preferIncomingOnExactTie"/> is true and both rows
    /// are recovered.
    /// </summary>
    private static bool ShouldPreferIncoming(
        DateTimeOffset? existingTime,
        bool? existingRecovery,
        DateTimeOffset? incomingTime,
        bool? incomingRecovery,
        bool preferIncomingOnExactTie)
    {
        var existingTicks = existingTime?.UtcTicks ?? long.MinValue;
        var incomingTicks = incomingTime?.UtcTicks ?? long.MinValue;
        if (incomingTicks != existingTicks)
        {
            return incomingTicks > existingTicks;
        }

        var existingIsRecovered = existingRecovery == true;
        var incomingIsRecovered = incomingRecovery == true;
        if (incomingIsRecovered != existingIsRecovered)
        {
            return incomingIsRecovered;
        }

        return preferIncomingOnExactTie && incomingIsRecovered;
    }

    private static long? ToDb(bool? value) => value is null ? null : value.Value ? 1L : 0L;

    private static bool? GetNullableBool(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal) != 0;

    private static double? GetNullableDouble(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);

    private static DateTimeOffset? GetNullableTimestamp(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? null
            : DateTimeOffset.Parse(
                reader.GetString(ordinal),
                null,
                System.Globalization.DateTimeStyles.RoundtripKind);

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }
}

/// <summary>
/// A single stored compass reading.
/// </summary>
public sealed record CompassReading(long Id, double HeadingDegrees, DateTimeOffset RecordedAt);

/// <summary>
/// A single radiosonde row imported from a CSV/TSV export.
/// </summary>
public sealed record RadiosondeReading(
    string RadiosondeId,
    bool? Recovery,
    double? Lat,
    double? Lon,
    double? Alt,
    DateTimeOffset? TimeReceived,
    double? LosLat,
    double? LosLon,
    double? LosAlt,
    double? VelH,
    double? VelV,
    string? Type,
    string? RecoveredBy,
    string? Notes,
    bool Favorites,
    bool MarkDelete);

/// <summary>
/// A radiosonde row as stored in the database, including its row id.
/// </summary>
public sealed record StoredRadiosondeReading(
    long Id,
    string RadiosondeId,
    bool? Recovery,
    double? Lat,
    double? Lon,
    double? Alt,
    DateTimeOffset? TimeReceived,
    double? LosLat,
    double? LosLon,
    double? LosAlt,
    double? VelH,
    double? VelV,
    string? Type,
    string? RecoveredBy,
    string? Notes,
    bool Favorites,
    bool MarkDelete)
{
    /// <summary>
    /// Display-only number derived from TimeReceived when the Database view
    /// loads its rows. It is never written to SQLite; <see cref="Id"/> remains
    /// the internal rowid used for selection and updates.
    /// </summary>
    public int DisplayId { get; init; }
}

/// <summary>
/// Outcome of merging imported readings into the main database.
/// </summary>
public sealed record RadiosondeMergeResult(
    int Added,
    int Updated,
    int Unchanged,
    int DuplicatesRemoved = 0);

/// <summary>
/// A saved geofence without its vertices, used for pickers and lists.
/// </summary>
public sealed record GeofenceSummary(
    long Id,
    string Name,
    int VertexCount,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// Thrown when a geofence name is already in use (case-insensitive).
/// </summary>
public sealed class GeofenceNameConflictException(string message) : Exception(message);
