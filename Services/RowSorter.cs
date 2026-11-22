namespace CompassTrackerExplorer.Services;

/// <summary>
/// Columns that can be sorted on the Database page.
/// </summary>
public enum DatabaseSortColumn
{
    /// <summary>The display ID derived from TimeReceived, not the SQLite rowid.</summary>
    Id,
    Sonde,
    Received,
    Latitude,
    Longitude,
    Distance,
    Altitude,
    Agl,
    Type,
    Recovery,
    RecoveredBy,
    Favorites,
    MarkDelete
}

/// <summary>
/// The first click on a header is descending, the second ascending.
/// </summary>
public enum DatabaseSortDirection
{
    Descending,
    Ascending
}

/// <summary>
/// One active sort. The order of the list is the priority order.
/// </summary>
public sealed record DatabaseSort(DatabaseSortColumn Column, DatabaseSortDirection Direction);

/// <summary>
/// Applies the header sort state to stored radio sonde rows. Kept independent
/// of the page and AppSettings so the tri-state, multi-column rules can be
/// tested without package identity.
/// </summary>
public sealed class RowSorter
{
    private readonly List<DatabaseSort> _sorts = [];

    /// <summary>
    /// Active sorts in priority order.
    /// </summary>
    public IReadOnlyList<DatabaseSort> Sorts => _sorts;

    /// <summary>
    /// One-based sort priority for a column, or zero when it is not sorted.
    /// </summary>
    public int PriorityOf(DatabaseSortColumn column)
    {
        for (var index = 0; index < _sorts.Count; index++)
        {
            if (_sorts[index].Column == column)
            {
                return index + 1;
            }
        }

        return 0;
    }

    /// <summary>
    /// Cycles a column: none → descending → ascending → none. A newly selected
    /// column is appended, so existing columns keep their higher priority.
    /// Returns the new sort, or null when the column was turned off.
    /// </summary>
    public DatabaseSort? Cycle(DatabaseSortColumn column)
    {
        var index = _sorts.FindIndex(sort => sort.Column == column);
        if (index < 0)
        {
            var added = new DatabaseSort(column, DatabaseSortDirection.Descending);
            _sorts.Add(added);
            return added;
        }

        var current = _sorts[index];
        if (current.Direction == DatabaseSortDirection.Descending)
        {
            var ascending = current with { Direction = DatabaseSortDirection.Ascending };
            _sorts[index] = ascending;
            return ascending;
        }

        _sorts.RemoveAt(index);
        return null;
    }

    /// <summary>
    /// Returns a sorted copy of the rows. With no active sorts, the original
    /// database order is preserved. Null or blank values always sort last,
    /// regardless of direction.
    /// </summary>
    public IReadOnlyList<StoredRadiosondeReading> Apply(
        IEnumerable<StoredRadiosondeReading> rows,
        GeoPoint? reference)
    {
        var source = rows.ToList();
        if (_sorts.Count == 0)
        {
            return source;
        }

        IOrderedEnumerable<StoredRadiosondeReading>? ordered = null;
        foreach (var sort in _sorts)
        {
            var comparer = CreateComparer(sort.Column, sort.Direction, reference);
            ordered = ordered is null
                ? source.OrderBy(row => row, comparer)
                : ordered.ThenBy(row => row, comparer);
        }

        return ordered!.ToList();
    }

    private static IComparer<StoredRadiosondeReading> CreateComparer(
        DatabaseSortColumn column,
        DatabaseSortDirection direction,
        GeoPoint? reference) =>
        Comparer<StoredRadiosondeReading>.Create((left, right) =>
        {
            var leftValue = GetSortValue(left, column, reference);
            var rightValue = GetSortValue(right, column, reference);

            if (leftValue is null && rightValue is null)
            {
                return 0;
            }

            if (leftValue is null)
            {
                return 1;
            }

            if (rightValue is null)
            {
                return -1;
            }

            var result = CompareValues(leftValue, rightValue);
            return direction == DatabaseSortDirection.Ascending ? result : -Math.Sign(result);
        });

    private static int CompareValues(object left, object right) =>
        left switch
        {
            string leftText when right is string rightText =>
                StringComparer.CurrentCultureIgnoreCase.Compare(leftText, rightText),
            IComparable comparable => comparable.CompareTo(right),
            _ => 0
        };

    private static object? GetSortValue(
        StoredRadiosondeReading row,
        DatabaseSortColumn column,
        GeoPoint? reference) =>
        column switch
        {
            DatabaseSortColumn.Id => row.DisplayId,
            DatabaseSortColumn.Sonde => row.RadiosondeId,
            DatabaseSortColumn.Received => row.TimeReceived,
            DatabaseSortColumn.Latitude => Finite(row.Lat),
            DatabaseSortColumn.Longitude => Finite(row.Lon),
            DatabaseSortColumn.Distance => DistanceDisplay.DistanceKilometers(row.Lat, row.Lon, reference),
            DatabaseSortColumn.Altitude => Finite(row.Alt),
            DatabaseSortColumn.Agl => Finite(ReadingFilter.GetAgl(row.LosAlt, row.Alt)),
            DatabaseSortColumn.Type => row.Type,
            DatabaseSortColumn.Recovery => row.Recovery,
            DatabaseSortColumn.RecoveredBy => row.RecoveredBy,
            DatabaseSortColumn.Favorites => row.Favorites,
            DatabaseSortColumn.MarkDelete => row.MarkDelete,
            _ => null
        };

    private static object? Finite(double? value) =>
        value is { } number && !double.IsNaN(number) && !double.IsInfinity(number)
            ? number
            : null;
}
