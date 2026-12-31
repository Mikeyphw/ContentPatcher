using System;
using Pathoschild.Stardew.Common.Utilities;

namespace ContentPatcher.Framework.Performance;

/// <summary>Exact-string memo for the qualified built-in, pure clock normalization only.</summary>
internal static class NormalizedConditionCache
{
    private static readonly AdaptiveCache<string, IInvariantSet> Cache = new(4L * 1024 * 1024, 256, 4096);

    internal static IInvariantSet Get(string value, Func<IInvariantSet> create)
    {
        if (value.Length > 1024)
            return create();
        if (Cache.TryGet(value, out IInvariantSet result))
            return result;
        result = create();
        if (result.Count <= 128)
            Cache.Put(value, result, 192 + 4L * value.Length + 96L * result.Count);
        return result;
    }

    public static string Stats() => Cache.Snapshot().ToString();
}
