using Microsoft.Data.Sqlite;
using Windows.Storage;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// Stores compass and radiosonde readings in a local SQLite database under the app's local folder.
/// </summary>
public sealed class DatabaseService
{
    private const string DatabaseFileName = "compasstracker.db";

    private readonly string _connectionString;

    public DatabaseService(string? databasePath = null)
    {
        DatabasePath = databasePath
            ?? Path.Combine(ApplicationData.Current.LocalFolder.Path, DatabaseFileName);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true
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
                Favorites INTEGER NOT NULL DEFAULT 0,
                MarkDelete INTEGER NOT NULL DEFAULT 0,
                ImportedAtUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_RadiosondeReadings_RadiosondeId
                ON RadiosondeReadings (RadiosondeId);

            CREATE INDEX IF NOT EXISTS IX_RadiosondeReadings_TimeReceived
                ON RadiosondeReadings (TimeReceived);
            """;

        await command.ExecuteNonQueryAsync();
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

        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO RadiosondeReadings (
                RadiosondeId, Recovery, Lat, Lon, Alt, TimeReceived,
                LosLat, LosLon, LosAlt, VelH, VelV, Type, Favorites, MarkDelete, ImportedAtUtc)
            VALUES (
                $id, $recovery, $lat, $lon, $alt, $timeReceived,
                $losLat, $losLon, $losAlt, $velH, $velV, $type, $favorites, $markDelete, $importedAt);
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
            favorites.Value = reading.Favorites ? 1L : 0L;
            markDelete.Value = reading.MarkDelete ? 1L : 0L;
            importedAt.Value = importTimestamp;

            await command.ExecuteNonQueryAsync();
        }

        transaction.Commit();
        return readings.Count;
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
    /// Returns stored radiosonde rows, newest first, optionally limited to a
    /// great-circle radius around a position (predicted landing coordinates).
    /// </summary>
    public async Task<IReadOnlyList<StoredRadiosondeReading>> GetRadiosondeReadingsAsync(
        int limit = 1000,
        GeoFilter? filter = null)
    {
        await using var connection = await OpenConnectionAsync();

        var command = connection.CreateCommand();

        if (filter is null)
        {
            command.CommandText =
                """
                SELECT Id, RadiosondeId, Recovery, Lat, Lon, Alt, TimeReceived,
                       LosLat, LosLon, LosAlt, VelH, VelV, Type, Favorites, MarkDelete
                FROM RadiosondeReadings
                ORDER BY Id DESC
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$limit", limit);
        }
        else
        {
            var bounds = GeoMath.GetBoundingBox(filter);
            command.CommandText =
                """
                SELECT Id, RadiosondeId, Recovery, Lat, Lon, Alt, TimeReceived,
                       LosLat, LosLon, LosAlt, VelH, VelV, Type, Favorites, MarkDelete
                FROM RadiosondeReadings
                WHERE Lat IS NOT NULL AND Lon IS NOT NULL
                  AND Lat BETWEEN $minLat AND $maxLat
                  AND Lon BETWEEN $minLon AND $maxLon
                ORDER BY Id DESC;
                """;
            command.Parameters.AddWithValue("$minLat", bounds.MinLat);
            command.Parameters.AddWithValue("$maxLat", bounds.MaxLat);
            command.Parameters.AddWithValue("$minLon", bounds.MinLon);
            command.Parameters.AddWithValue("$maxLon", bounds.MaxLon);
        }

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
            .Where(row => row.Lat is { } lat && row.Lon is { } lon
                && GeoMath.DistanceKilometers(
                    filter.CenterLatitude,
                    filter.CenterLongitude,
                    lat,
                    lon) <= filter.RadiusKilometers)
            .Take(limit)
            .ToList();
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
            reader.GetInt64(13) != 0,
            reader.GetInt64(14) != 0);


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
    bool Favorites,
    bool MarkDelete);
