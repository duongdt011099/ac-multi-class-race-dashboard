namespace MulticlassRace.ViewModels;

/// <summary>Ordering and summary rules for a championship's season list.</summary>
public static class SeasonList
{
    /// <summary>
    /// Seasons still being raced come first (in progress, then not started, then those needing rounds), each group by
    /// name; completed seasons follow, most recently finished first.
    /// </summary>
    public static IReadOnlyList<SeasonModel> Order(IEnumerable<SeasonModel> seasons)
    {
        var list = seasons.ToList();

        var open = list
            .Where(s => !s.IsFinished)
            .OrderBy(s => s.State)
            .ThenBy(s => s.SeasonName, StringComparer.OrdinalIgnoreCase);

        var completed = list
            .Where(s => s.IsFinished)
            .OrderByDescending(s => s.FinishedAt ?? DateTime.MinValue)
            .ThenByDescending(s => s.SeasonName, StringComparer.OrdinalIgnoreCase);

        return open.Concat(completed).ToList();
    }

    /// <summary>Short line under the list header, e.g. "3 seasons · 1 in progress · 2 completed".</summary>
    public static string Summary(IReadOnlyCollection<SeasonModel> seasons)
    {
        var total = seasons.Count;
        var parts = new List<string> { AppText.Get("season.summary.total", total) };
        var completed = seasons.Count(s => s.IsFinished);
        var open = total - completed;

        if (open > 0)
        {
            parts.Add(AppText.Get("season.summary.open", open));
        }

        if (completed > 0)
        {
            parts.Add(AppText.Get("season.summary.completed", completed));
        }

        return string.Join(" · ", parts);
    }
}
