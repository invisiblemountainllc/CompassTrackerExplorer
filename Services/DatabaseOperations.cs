namespace CompassTrackerExplorer.Services;

/// <summary>
/// Pure helpers for moving radiosonde rows between databases. A row is
/// identified by its <see cref="StoredRadiosondeReading.RadiosondeId"/>; when a
/// database holds several rows for one sonde id, only the row with the latest
/// received time counts.
/// </summary>
public static class DatabaseOperations
{
    /// <summary>
    /// Reduces rows to one per sonde id, keeping the row with the latest
    /// received time. Rows without a received time rank below any timestamp;
    /// ties keep the row with the larger id. The result is ordered by sonde id.
    /// </summary>
    public static IReadOnlyList<StoredRadiosondeReading> DedupeBySondeId(
        IReadOnlyList<StoredRadiosondeReading> rows)
    {
        var best = new Dictionary<string, StoredRadiosondeReading>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (!best.TryGetValue(row.RadiosondeId, out var current) || IsNewer(row, current))
            {
                best[row.RadiosondeId] = row;
            }
        }

        return best.Values
            .OrderBy(row => row.RadiosondeId, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Reduces freshly imported readings to one per sonde id, keeping the row
    /// with the latest received time. If times are identical, Recovery=true wins.
    /// Rows without a received time rank below any timestamp; ties keep the
    /// first row in the supplied order.
    /// </summary>
    public static IReadOnlyList<RadiosondeReading> DedupeIncomingBySondeId(
        IReadOnlyList<RadiosondeReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);

        var best = new Dictionary<string, (int Index, RadiosondeReading Row)>(StringComparer.Ordinal);
        for (var index = 0; index < readings.Count; index++)
        {
            var row = readings[index];
            if (!best.TryGetValue(row.RadiosondeId, out var current) ||
                IsNewer(row.TimeReceived, row.Recovery, index, current.Row.TimeReceived, current.Row.Recovery, current.Index))
            {
                best[row.RadiosondeId] = (index, row);
            }
        }

        return best.Values
            .OrderBy(entry => entry.Index)
            .Select(entry => entry.Row)
            .ToList();
    }

    /// <summary>
    /// Finds the rows that must be deleted to leave one row per sonde id. The
    /// row with the latest received time is kept; rows without a received time
    /// rank below any timestamp, and ties keep the row with the larger id
    /// (the latest inserted entry).
    /// </summary>
    public static DuplicateRows FindDuplicateRows(
        IReadOnlyList<StoredRadiosondeReading> rows)
    {
        var duplicateGroups = rows
            .GroupBy(row => row.RadiosondeId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => new
            {
                Rows = group.ToList(),
                Keep = group.Aggregate((best, row) => IsNewer(row, best) ? row : best)
            })
            .ToList();

        var toDelete = duplicateGroups
            .SelectMany(group => group.Rows.Where(row => row.Id != group.Keep.Id))
            .OrderByDescending(row => row.Id)
            .ToList();

        return new DuplicateRows(toDelete, duplicateGroups.Count);
    }

    /// <summary>
    /// The rows whose sonde id is not already present in the destination, so an
    /// append never introduces a duplicate sonde id.
    /// </summary>
    public static IReadOnlyList<StoredRadiosondeReading> SelectNewRows(
        IReadOnlyList<StoredRadiosondeReading> sourceDeduped,
        IReadOnlySet<string> existingIds) =>
        sourceDeduped.Where(row => !existingIds.Contains(row.RadiosondeId)).ToList();

    /// <summary>
    /// Compares two databases by sonde id and returns the rows unique to each
    /// side plus how many sonde ids they share.
    /// </summary>
    public static SondeComparison Compare(
        IReadOnlyList<StoredRadiosondeReading> a,
        IReadOnlyList<StoredRadiosondeReading> b)
    {
        var aRows = DedupeBySondeId(a);
        var bRows = DedupeBySondeId(b);

        var aIds = new HashSet<string>(aRows.Select(row => row.RadiosondeId), StringComparer.Ordinal);
        var bIds = new HashSet<string>(bRows.Select(row => row.RadiosondeId), StringComparer.Ordinal);

        var uniqueToA = aRows.Where(row => !bIds.Contains(row.RadiosondeId)).ToList();
        var uniqueToB = bRows.Where(row => !aIds.Contains(row.RadiosondeId)).ToList();

        return new SondeComparison(uniqueToA, uniqueToB, aRows.Count - uniqueToA.Count);
    }

    /// <summary>
    /// Converts a stored row into the insertable form used by
    /// <see cref="DatabaseService.AddRadiosondeReadingsAsync"/>.
    /// </summary>
    public static RadiosondeReading ToReading(StoredRadiosondeReading row) =>
        new(
            row.RadiosondeId,
            row.Recovery,
            row.Lat,
            row.Lon,
            row.Alt,
            row.TimeReceived,
            row.LosLat,
            row.LosLon,
            row.LosAlt,
            row.VelH,
            row.VelV,
            row.Type,
            row.RecoveredBy,
            row.Notes,
            row.Favorites,
            row.MarkDelete);

    private static bool IsNewer(StoredRadiosondeReading candidate, StoredRadiosondeReading current)
    {
        var candidateTime = candidate.TimeReceived ?? DateTimeOffset.MinValue;
        var currentTime = current.TimeReceived ?? DateTimeOffset.MinValue;

        return candidateTime != currentTime
            ? candidateTime > currentTime
            : candidate.Id > current.Id;
    }

    private static bool IsNewer(
        DateTimeOffset? candidateTime,
        bool? candidateRecovery,
        int candidateIndex,
        DateTimeOffset? currentTime,
        bool? currentRecovery,
        int currentIndex)
    {
        var candidateTicks = candidateTime?.UtcTicks ?? long.MinValue;
        var currentTicks = currentTime?.UtcTicks ?? long.MinValue;

        if (candidateTicks != currentTicks)
        {
            return candidateTicks > currentTicks;
        }

        var candidateIsRecovered = candidateRecovery == true;
        var currentIsRecovered = currentRecovery == true;
        if (candidateIsRecovered != currentIsRecovered)
        {
            return candidateIsRecovered;
        }

        return candidateIndex < currentIndex;
    }
}

/// <summary>
/// The rows to delete to remove duplicate sonde ids, plus how many sonde ids
/// had more than one row.
/// </summary>
public sealed record DuplicateRows(
    IReadOnlyList<StoredRadiosondeReading> RowsToDelete,
    int DuplicateSondeIdCount)
{
    public int DuplicateRowCount => RowsToDelete.Count;
}

/// <summary>
/// The outcome of comparing two databases: the rows unique to each side and the
/// number of sonde ids they have in common.
/// </summary>
public sealed record SondeComparison(
    IReadOnlyList<StoredRadiosondeReading> UniqueToA,
    IReadOnlyList<StoredRadiosondeReading> UniqueToB,
    int CommonCount);
