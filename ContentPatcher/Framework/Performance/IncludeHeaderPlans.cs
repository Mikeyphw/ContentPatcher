using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ContentPatcher.Framework.ConfigModels;

namespace ContentPatcher.Framework.Performance;

/// <summary>Compile deterministic pre-migration split/name plans, including recursive Include branches.
/// Live patch payloads, migrations, validation, parent paths, local tokens and registration remain native.
/// </summary>
internal static class IncludeHeaderPlans
{
    private sealed record Step(int Source, bool UseOriginal, string? Target, string? FromFile, string? LogName);
    private static readonly AdaptiveCache<string, Step[]> Cache = new(8L * 1024 * 1024, 128, 1024);

    public static PatchConfig[] Prepare(PatchConfig[] raw, Func<IEnumerable<PatchConfig>, IEnumerable<PatchConfig>> split, Action<PatchConfig[]> name)
    {
        if (!TryKey(raw, out string key))
        {
            PatchConfig[] native = split(raw).ToArray();
            name(native);
            return native;
        }
        if (!Cache.TryGet(key, out Step[] plan))
        {
            List<(int Index, bool Original, PatchConfig Header)> headers = [];
            for (int i = 0; i < raw.Length; i++)
            {
                PatchConfig source = raw[i];
                // Only the four fields actually read by native SplitPatches and UniquelyNamePatches.
                PatchConfig header = new() { Action = source.Action, Target = source.Target, FromFile = source.FromFile, LogName = source.LogName };
                foreach (PatchConfig part in split([header]))
                    headers.Add((i, ReferenceEquals(header, part), part));
            }
            name(headers.Select(x => x.Header).ToArray());
            plan = headers.Select(x => new Step(x.Index, x.Original, x.Header.Target, x.Header.FromFile, x.Header.LogName)).ToArray();
            long weight = 128 + 2L * key.Length;
            foreach (Step step in plan)
                weight += 96 + 2L * ((step.Target?.Length ?? 0) + (step.FromFile?.Length ?? 0) + (step.LogName?.Length ?? 0));
            if (plan.Length <= 4096)
                Cache.Put(key, plan, weight);
        }
        PatchConfig[] result = new PatchConfig[plan.Length];
        for (int i = 0; i < plan.Length; i++)
        {
            Step step = plan[i];
            // The original split path uses this same copy constructor; don't share payload objects.
            PatchConfig patch = step.UseOriginal ? raw[step.Source] : new PatchConfig(raw[step.Source]);
            patch.Target = step.Target;
            patch.FromFile = step.FromFile;
            patch.LogName = step.LogName;
            result[i] = patch;
        }
        return result;
    }

    private static bool TryKey(PatchConfig[] raw, out string key)
    {
        key = "";
        if (raw.Length == 0 || raw.Length > 512)
            return false;
        var builder = new StringBuilder();
        var seen = new HashSet<PatchConfig>(ReferenceEqualityComparer.Instance);
        foreach (PatchConfig source in raw)
        {
            if (source == null || source.GetType() != typeof(PatchConfig) || !seen.Add(source))
                return false;
            foreach (string? value in new[] { source.Action, source.Target, source.FromFile, source.LogName })
            {
                if (value != null && value.Length > 4096)
                    return false;
                builder.Append(value?.Length ?? -1).Append(':').Append(value);
                if (builder.Length > 32768)
                    return false;
            }
        }
        key = builder.ToString();
        return true;
    }

    public static string Stats() => Cache.Snapshot().ToString();
}
