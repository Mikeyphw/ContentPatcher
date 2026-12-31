using Pathoschild.Stardew.Common.Utilities;

namespace ContentPatcher.Framework.Performance;

/// <summary>Intern immutable singleton sets, preserving the native exact spelling and predefined values.</summary>
internal static class ConstantValueCache
{
    private static readonly AdaptiveCache<string, IInvariantSet> Cache = new(8L * 1024 * 1024, 2048, 32768);

    public static IInvariantSet Get(string value)
    {
        if (value == null || value.Length > 256)
            return new InvariantSet(value!);
        if (Cache.TryGet(value, out IInvariantSet set))
            return set;
        set = new InvariantSet(value);
        Cache.Put(value, set, 256 + 2L * value.Length);
        return set;
    }

    public static string Stats() => Cache.Snapshot().ToString();
}
