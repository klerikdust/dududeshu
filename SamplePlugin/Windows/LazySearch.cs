using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SamplePlugin.Services;

namespace SamplePlugin.Windows;

/// <summary>
/// A <see cref="FuzzySearch"/> over a list, run off the draw thread a moment after typing
/// stops, so searching thousands of lines never stalls a frame. The page calls
/// <see cref="Update"/> every frame with the query and the list, and draws <see cref="Results"/>,
/// which keep the last finished search's matches until the next one arrives. A list that
/// changes under an active query (a refresh) is searched again the same way.
/// </summary>
internal sealed class LazySearch<T>(Func<T, IEnumerable<string?>> texts)
{
    // Long enough that a word typed at speed is one search, short enough not to feel slow.
    private const long DelayMs = 150;

    private sealed record Finished(int Generation, IReadOnlyList<T> Matches);

    private IReadOnlyList<T> items = Array.Empty<T>();
    private string text = string.Empty;
    private FuzzySearch query = new(string.Empty);
    private long changedAt;
    // Bumped whenever the query or the list changes; a search that finishes for an
    // older generation is dropped.
    private int generation;
    private int started = -1;
    private int delivered;
    private bool queryChanged;
    private Finished? finished;

    /// <summary>The list itself while nothing is typed, otherwise the matches, best first.</summary>
    public IReadOnlyList<T> Results { get; private set; } = Array.Empty<T>();

    /// <summary>True while the query has something to look for.</summary>
    public bool IsActive => query.IsActive;

    /// <summary>True while the results on show are not yet for the current query and list.</summary>
    public bool IsSearching => IsActive && delivered != generation;

    /// <summary>True on the frame results for a different query arrived: the list should start from the top.</summary>
    public bool NewQuery { get; private set; }

    public void Update(string search, IReadOnlyList<T> list)
    {
        NewQuery = false;
        var now = Environment.TickCount64;
        if (search != text || !ReferenceEquals(list, items))
        {
            if (search != text)
            {
                text = search;
                query = new FuzzySearch(search);
                queryChanged = true;
            }

            items = list;
            generation++;
            changedAt = now;

            // Nothing to look for: the list is the result, at once.
            if (!query.IsActive)
            {
                Deliver(items);
                return;
            }
        }

        if (Interlocked.Exchange(ref finished, null) is { } done && done.Generation == generation)
            Deliver(done.Matches);

        if (!query.IsActive || started == generation || now - changedAt < DelayMs)
            return;

        started = generation;
        var (wanted, ranked, source) = (generation, query, items);
        _ = Task.Run(() =>
        {
            IReadOnlyList<T> matches;
            try
            {
                matches = ranked.Rank(source, texts);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning($"[dudu的書] search failed: {ex.Message}");
                matches = Array.Empty<T>();
            }

            Publish(new Finished(wanted, matches));
        });
    }

    // Two searches can overlap when the list changes mid-search; a slower, older one
    // must not overwrite the newer result before the draw thread takes it.
    private void Publish(Finished result)
    {
        Finished? current;
        do
        {
            current = Volatile.Read(ref finished);
            if (current != null && current.Generation > result.Generation)
                return;
        }
        while (Interlocked.CompareExchange(ref finished, result, current) != current);
    }

    private void Deliver(IReadOnlyList<T> results)
    {
        Results = results;
        delivered = generation;
        NewQuery = queryChanged;
        queryChanged = false;
    }
}
