namespace AmoyFeels.Animate;

/// <summary>
/// Depth sorting for top-down games. The renderer paints later-drawn sprites ON TOP
/// (call order within a layer), so a correct back-to-front submission draws the
/// FURTHEST sprite FIRST.
///
/// CONVENTION (world Y-UP, top-down camera): the larger a sprite's world Y, the
/// higher it sits on the screen and the FURTHER AWAY it is. Therefore
/// <see cref="SortByDepth{T}"/> sorts DESCENDING by world Y — far to near, i.e. the
/// exact order to hand sprites to DrawSprite within one layer. (For a Y-DOWN key,
/// screen-space keys, or the opposite overlap rule, use <see cref="SortAscending{T}"/>
/// / <see cref="SortDescending{T}"/> directly.)
///
/// All sorts are STABLE (equal keys keep their relative order — so overlapping
/// sprites at the same depth stay deterministic) and allocation-free: a guarded
/// binary insertion sort over the caller's span. Fine for per-frame depth batches
/// up to a few thousand sprites.
/// </summary>
public static class YSort
{
    /// <summary>Stable ascending sort by key (smallest first). Alias of <see cref="SortAscending{T}"/>.</summary>
    public static void Sort<T>(Span<T> items, Func<T, float> key) => SortAscending(items, key);

    /// <summary>Stable sort, ascending key order (smallest key drawn first).</summary>
    public static void SortAscending<T>(Span<T> items, Func<T, float> key) =>
        SortCore(items, key, descending: false);

    /// <summary>Stable sort, descending key order (largest key drawn first).</summary>
    public static void SortDescending<T>(Span<T> items, Func<T, float> key) =>
        SortCore(items, key, descending: true);

    /// <summary>
    /// Stable back-to-front depth order for a top-down game with a Y-UP world:
    /// DESCENDING world Y (far = large Y first). Pass a key returning the sprite's
    /// world Y; the result is the submission order for DrawSprite within one layer.
    /// </summary>
    public static void SortByDepth<T>(Span<T> items, Func<T, float> worldY) =>
        SortCore(items, worldY, descending: true);

    private static void SortCore<T>(Span<T> items, Func<T, float> key, bool descending)
    {
        if (key is null)
            throw new ArgumentNullException(nameof(key));

        // Stable binary insertion sort: O(n log n) comparisons, O(n^2) moves worst
        // case — the right trade for small-to-medium per-frame batches, with zero
        // allocations and no tie-breaking noise.
        for (var i = 1; i < items.Length; i++)
        {
            var item = items[i];
            var k = key(item);

            // Find the insertion point among items[0..i): first index whose key is
            // strictly past `k` in the sort direction (strict comparison keeps equals
            // in original order = stability).
            var lo = 0;
            var hi = i;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                var midKey = key(items[mid]);
                var past = descending ? midKey < k : midKey > k;
                if (past)
                    hi = mid;
                else
                    lo = mid + 1;
            }

            // Shift items[lo..i) right by one and drop `item` in.
            var j = i;
            while (j > lo)
            {
                items[j] = items[j - 1];
                j--;
            }

            items[lo] = item;
        }
    }
}
