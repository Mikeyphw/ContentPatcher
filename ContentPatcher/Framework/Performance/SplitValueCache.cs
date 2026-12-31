using System;
using Pathoschild.Stardew.Common.Utilities;

namespace ContentPatcher.Framework.Performance;

/// <summary>Cache the exact native split/deduplication of short, evaluated strings, never provider invocations.</summary>
internal static class SplitValueCache
{
    private static readonly AdaptiveCache<string, IInvariantSet> Cache = new(4 * 1024 * 1024, 256, 8192);

    public static IInvariantSet Get(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return InvariantSets.Empty;
        if (value.Length > 1024)
            return Build(value);
        if (Cache.TryGet(value, out var result))
            return result;
        result = Build(value);
        Cache.Put(value, result, 512 + 4L * value.Length + 96L * result.Count);
        return result;
    }

    private static IInvariantSet Build(string value) => InvariantSets.From(value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
