using Atlas.RepeatSearch.Data.Context;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Utilities.RerunFailedSearches;

public interface IRepeatSearchHistoryReader
{
    /// <summary>
    /// Returns the ids of the given repeat searches that have a row in <c>[RepeatSearch].[RepeatSearchHistoryRecords]</c>.
    /// A repeat search writes this row when it changes the stored result set of its original search, right after it
    /// sends its matching results notification. A repeat search request with a recorded id sends no results, so the
    /// request must not be sent again.
    /// </summary>
    Task<IReadOnlySet<string>> GetRecordedRepeatSearchIds(IReadOnlyCollection<string> repeatSearchIds);
}

public class RepeatSearchHistoryReader : IRepeatSearchHistoryReader
{
    private readonly Func<RepeatSearchContext> contextFactory;

    public RepeatSearchHistoryReader(Func<RepeatSearchContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    public async Task<IReadOnlySet<string>> GetRecordedRepeatSearchIds(IReadOnlyCollection<string> repeatSearchIds)
    {
        if (repeatSearchIds.Count == 0)
        {
            return new HashSet<string>();
        }

        await using var context = contextFactory();

        var recorded = await context.RepeatSearchHistoryRecords
            .Where(r => repeatSearchIds.Contains(r.RepeatSearchRequestId))
            .Select(r => r.RepeatSearchRequestId)
            .Distinct()
            .ToListAsync();

        // SQL Server compares the ids without case, so the set does too.
        return recorded.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
