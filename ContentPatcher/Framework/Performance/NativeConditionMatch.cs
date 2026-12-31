using System;
using System.Collections.Generic;
using System.Linq;
using Pathoschild.Stardew.Common.Utilities;

namespace ContentPatcher.Framework.Performance;

/// <summary>Fast intersection for exact native immutable sets, with the original semantics for other implementations.</summary>
internal static class NativeConditionMatch
{
    [ThreadStatic]
    private static Scope? Current;

    private sealed class Scope : IDisposable
    {
        public readonly Dictionary<(IInvariantSet, IInvariantSet), bool> Results = [];
        public readonly Dictionary<IInvariantSet, string> Texts = new(ReferenceEqualityComparer.Instance);
        public int TextChars;
        public int Depth = 1;
        public void Dispose()
        {
            if (--this.Depth == 0)
                Current = null;
        }
    }

    public static IDisposable Enter()
    {
        if (Current is { } scope)
        {
            scope.Depth++;
            return scope;
        }
        return Current = new Scope();
    }

    public static string FormatValues(IInvariantSet values)
    {
        if (!ContextCompilation.Enabled || values.GetType() != typeof(InvariantSet))
            return string.Join(", ", values.ToArray());
        if (values.Count == 0)
            return string.Empty;
        if (values.Count == 1)
            return values.First() ?? string.Empty;
        if (Current is { } scope && values.Count <= 64)
        {
            if (scope.Texts.TryGetValue(values, out string? cached))
                return cached;
            string text = string.Join(", ", values);
            if (scope.Texts.Count < 4096 && text.Length <= 4096 && scope.TextChars + text.Length <= 262144)
            {
                scope.Texts.Add(values, text);
                scope.TextChars += text.Length;
            }
            return text;
        }
        return string.Join(", ", values);
    }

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
            // Native InvariantSet has reference equality and immutable contents.
            // Keep identity pairs only within this synchronous context update.
            if (Current is { } scope)
            {
                var key = (actual, expected);
                if (scope.Results.TryGetValue(key, out bool cached))
                    return cached;
                bool match = actual.Any(value => expected.Contains(value));
                if (scope.Results.Count < 4096 && actual.Count <= 64 && expected.Count <= 64)
                    scope.Results.TryAdd(key, match);
                return match;
            }
        }
        return actual.Any(value => expected.Contains(value));
    }
}
