using System.IO.Compression;

namespace CompassTrackerExplorer.Services;

/// <summary>
/// One physical database file included in a backup zip. ArchiveIndex is -1 for
/// the main database and 0 through 9 for archive1.db through archive10.db.
/// </summary>
public sealed record DatabaseBackupEntry(int ArchiveIndex, string FileName, string SourcePath);

/// <summary>
/// The work to perform for one database during a restore. Rows are already
/// deduplicated and filtered against the destination for Append mode.
/// </summary>
public sealed record DatabaseRestorePlan(
    int ArchiveIndex,
    bool Overwrite,
    int BackupRowCount,
    int RowsToWrite,
    int SkippedDuplicateCount,
    IReadOnlyList<RadiosondeReading> Rows);

/// <summary>
/// Creates and reads a single zip containing the main database plus all ten
/// archive databases. Restore imports radiosonde rows into the matching local
/// database using the same sonde-id duplicate rules as the copy operation.
/// Kept independent of WinUI and ApplicationData so it can be tested offline.
/// </summary>
public static class DatabaseBackupService
{
    /// <summary>
    /// Index used for the main database in backup entries and restore plans.
    /// </summary>
    public const int MainArchiveIndex = -1;

    /// <summary>
    /// Number of fixed archive databases. Keep in sync with
    /// <see cref="DatabaseArchiveService.ArchiveCount"/>.
    /// </summary>
    public const int ArchiveCount = 10;

    private static readonly StringComparer FileNameComparer = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Physical file name used inside the zip for a database index.
    /// </summary>
    public static string GetFileName(int archiveIndex)
    {
        ValidateArchiveIndex(archiveIndex);
        return archiveIndex == MainArchiveIndex
            ? DatabaseService.DatabaseFileName
            : $"archive{archiveIndex + 1}.db";
    }

    /// <summary>
    /// Builds the fixed list of eleven databases to back up.
    /// </summary>
    public static IReadOnlyList<DatabaseBackupEntry> BuildEntries(
        string mainPath,
        IReadOnlyList<string> archivePaths)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainPath);
        ArgumentNullException.ThrowIfNull(archivePaths);

        if (archivePaths.Count != ArchiveCount)
        {
            throw new ArgumentException(
                $"Exactly {ArchiveCount} archive paths are required.",
                nameof(archivePaths));
        }

        var entries = new List<DatabaseBackupEntry>(ArchiveCount + 1)
        {
            new(MainArchiveIndex, GetFileName(MainArchiveIndex), mainPath)
        };

        for (var index = 0; index < ArchiveCount; index++)
        {
            var path = archivePaths[index];
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            entries.Add(new DatabaseBackupEntry(index, GetFileName(index), path));
        }

        return entries;
    }

    /// <summary>
    /// Writes every database into a zip file, including empty databases. The
    /// write goes to a temporary file first so a failure does not leave a
    /// partial backup at the chosen location.
    /// </summary>
    public static async Task CreateAsync(
        string zipPath,
        IReadOnlyList<DatabaseBackupEntry> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        ArgumentNullException.ThrowIfNull(entries);

        if (entries.Count == 0)
        {
            throw new ArgumentException("At least one database is required.", nameof(entries));
        }

        var names = new HashSet<string>(FileNameComparer);
        foreach (var entry in entries)
        {
            ValidateArchiveIndex(entry.ArchiveIndex);

            if (!string.Equals(entry.FileName, GetFileName(entry.ArchiveIndex), StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"Unexpected file name \"{entry.FileName}\" for database index {entry.ArchiveIndex}.",
                    nameof(entries));
            }

            if (!names.Add(entry.FileName))
            {
                throw new ArgumentException(
                    $"Duplicate database file name \"{entry.FileName}\".",
                    nameof(entries));
            }

            if (!File.Exists(entry.SourcePath))
            {
                throw new FileNotFoundException(
                    $"Database file \"{entry.FileName}\" does not exist.",
                    entry.SourcePath);
            }
        }

        var temporaryPath = zipPath + ".tmp";
        if (File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
        }

        try
        {
            await using (var output = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None))
            {
                using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
                foreach (var entry in entries)
                {
                    var zipEntry = archive.CreateEntry(entry.FileName, CompressionLevel.Optimal);
                    await using var source = new FileStream(
                        entry.SourcePath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.ReadWrite);
                    await using var destination = zipEntry.Open();
                    await source.CopyToAsync(destination);
                }
            }

            File.Move(temporaryPath, zipPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }

            throw;
        }
    }

    /// <summary>
    /// Returns the database indexes present in a backup zip. Unknown entries
    /// are ignored so a backup from a newer app version can still be read.
    /// </summary>
    public static async Task<IReadOnlySet<int>> InspectAsync(string zipPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);

        using var stream = File.OpenRead(zipPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        var fileNames = archive.Entries
            .Where(entry => entry.Name.Length > 0)
            .Select(entry => entry.Name)
            .ToHashSet(FileNameComparer);

        var found = new HashSet<int>();
        for (var index = MainArchiveIndex; index < ArchiveCount; index++)
        {
            if (fileNames.Contains(GetFileName(index)))
            {
                found.Add(index);
            }
        }

        return found;
    }

    /// <summary>
    /// Copies one database out of a zip into a temporary local file and reads
    /// its radiosonde rows. The caller owns and should delete tempDirectory.
    /// </summary>
    public static async Task<IReadOnlyList<StoredRadiosondeReading>> ReadRadiosondeRowsAsync(
        string zipPath,
        int archiveIndex,
        string tempDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDirectory);
        ValidateArchiveIndex(archiveIndex);

        var fileName = GetFileName(archiveIndex);

        using var stream = File.OpenRead(zipPath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        var entry = archive.Entries.FirstOrDefault(
            item => FileNameComparer.Equals(item.Name, fileName));
        if (entry is null)
        {
            throw new InvalidDataException($"The backup does not contain \"{fileName}\".");
        }

        Directory.CreateDirectory(tempDirectory);
        var tempPath = Path.Combine(tempDirectory, fileName);
        if (File.Exists(tempPath))
        {
            File.Delete(tempPath);
        }

        await using (var source = entry.Open())
        await using (var destination = new FileStream(tempPath, FileMode.Create, FileAccess.Write))
        {
            await source.CopyToAsync(destination);
        }

        // Pooling would keep the temporary SQLite file open and prevent cleanup.
        return await new DatabaseService(tempPath, pooling: false)
            .GetRadiosondeReadingsAsync(int.MaxValue);
    }

    /// <summary>
    /// Prepares one restore. Append deduplicates the backup by sonde id and
    /// skips ids already present locally, matching the Perform Operation copy
    /// behavior. Overwrite replaces all local radiosonde rows with the deduped
    /// backup rows.
    /// </summary>
    public static async Task<DatabaseRestorePlan> PrepareRestorePlanAsync(
        DatabaseService destination,
        IReadOnlyList<StoredRadiosondeReading> backupRows,
        int archiveIndex,
        bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(backupRows);
        ValidateArchiveIndex(archiveIndex);

        var deduped = DatabaseOperations.DedupeBySondeId(backupRows);
        IReadOnlyList<StoredRadiosondeReading> toWrite;
        var skipped = 0;

        if (overwrite)
        {
            toWrite = deduped;
        }
        else
        {
            var existingIds = await destination.GetRadiosondeIdsAsync();
            toWrite = DatabaseOperations.SelectNewRows(deduped, existingIds);
            skipped = deduped.Count - toWrite.Count;
        }

        return new DatabaseRestorePlan(
            archiveIndex,
            overwrite,
            deduped.Count,
            toWrite.Count,
            skipped,
            toWrite.Select(DatabaseOperations.ToReading).ToList());
    }

    /// <summary>
    /// Applies a prepared restore plan in a single database transaction.
    /// </summary>
    public static async Task<int> ApplyRestorePlanAsync(
        DatabaseService destination,
        DatabaseRestorePlan plan)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Rows.Count == 0)
        {
            return 0;
        }

        return plan.Overwrite
            ? await destination.ReplaceRadiosondeReadingsAsync(plan.Rows)
            : await destination.AddRadiosondeReadingsAsync(plan.Rows);
    }

    private static void ValidateArchiveIndex(int archiveIndex)
    {
        if (archiveIndex != MainArchiveIndex &&
            (archiveIndex < 0 || archiveIndex >= ArchiveCount))
        {
            throw new ArgumentOutOfRangeException(nameof(archiveIndex));
        }
    }
}
