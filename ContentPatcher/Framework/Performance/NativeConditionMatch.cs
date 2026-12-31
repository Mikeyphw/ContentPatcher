using System.Linq;
using Pathoschild.Stardew.Common.Utilities;

namespace ContentPatcher.Framework.Performance;

/// <summary>Fast intersection for exact native immutable sets, with the original semantics for other implementations.</summary>
internal static class NativeConditionMatch
{
    public static bool Matches(IInvariantSet actual, IInvariantSet expected)
    {
        if (actual.GetType() == typeof(InvariantSet) && expected.GetType() == typeof(InvariantSet))
        {
            if (expected.Count == 0)
                return false;
            if (expected.Count == 1 && actual.Count >= 4)
            {
                foreach (string value in expected)
                    return actual.Contains(value);
            }
        }
        return actual.Any(value => expected.Contains(value));
    }
}
