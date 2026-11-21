namespace CompassTrackerExplorer.Services;

/// <summary>
/// Assigns the numbers shown in the Database view's ID column. The number is
/// derived from each row's position in chronological TimeReceived order among
/// the rows currently displayed, so applying a filter renumbers them. The
/// SQLite rowid is never used for display.
/// </summary>
public static class DisplayRowNumbers
{
    /// <summary>
    /// Returns copies of the rows with <see cref="StoredRadiosondeReading.DisplayId"/>
    /// set to 1 for the oldest received time and to the row count for the newest.
    /// Rows without a received time are numbered last, and identical timestamps
    /// keep their existing order from the database query.
    /// </summary>
    public static IReadOnlyList<StoredRadiosondeReading> Assign(
        IEnumerable<StoredRadiosondeReading> rows)
    {
        var source = rows.ToList();
        var chronological = source
            .Select((row, index) => (Row: row, Index: index))
            .OrderBy(item => item.Row.TimeReceived.HasValue ? 0 : 1)
            .ThenBy(item => item.Row.TimeReceived)
            .ThenBy(item => item.Index)
            .ToList();

        var numbered = new StoredRadiosondeReading[source.Count];
        for (var number = 1; number <= chronological.Count; number++)
        {
            var item = chronological[number - 1];
            numbered[item.Index] = item.Row with { DisplayId = number };
        }

        return numbered;
    }
}
