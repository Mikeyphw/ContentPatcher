using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ContentPatcher.Framework.Patches;
using ContentPatcher.Framework.Conditions;

namespace ContentPatcher.Framework.Performance;

/// <summary>Startup configuration and process-wide counters (no asset names or content retained).</summary>
internal static class AssetDispatchOptimization
{
    public static bool Enabled { get; set; } = true;
    private static long PlanHits, PlanBuilds, GroupHits, GroupBuilds, DelegateBuilds;

    public static void PlanHit() => Interlocked.Increment(ref PlanHits);
    public static void PlanBuilt() => Interlocked.Increment(ref PlanBuilds);
    public static void GroupHit() => Interlocked.Increment(ref GroupHits);
    public static void GroupBuilt() => Interlocked.Increment(ref GroupBuilds);
    public static void DelegateBuilt() => Interlocked.Increment(ref DelegateBuilds);
    public static string Stats() => $"plans={Interlocked.Read(ref PlanHits)}/{Interlocked.Read(ref PlanBuilds)}; groups={Interlocked.Read(ref GroupHits)}/{Interlocked.Read(ref GroupBuilds)}; delegates={Interlocked.Read(ref DelegateBuilds)}";
}

/// <summary>Structural patch candidates in native global order. Readiness and locale are never cached.</summary>
internal sealed class AssetPatchPlan<T> where T : class
{
    public const int MaximumPatches = 512;
    private readonly Dictionary<PatchType, T[]> Candidates;
    private readonly Dictionary<PatchType, GroupEntry> Groups = [];
    private readonly object GroupGate = new();
    private sealed record GroupEntry(T[] Selected, T[][] Edits);

    private AssetPatchPlan(Dictionary<PatchType, T[]> candidates) => this.Candidates = candidates;

    public static AssetPatchPlan<T>? TryBuild(IReadOnlyCollection<T> patches, Func<T, PatchType> getType, Func<T, bool> qualify)
    {
        if (patches.Count == 0 || patches.Count > MaximumPatches)
            return null;

        Dictionary<PatchType, List<T>> lists = [];
        foreach (T patch in patches)
        {
            if (!qualify(patch))
                return null;
            PatchType kind = getType(patch);
            if (kind is not (PatchType.Load or PatchType.EditData or PatchType.EditMap or PatchType.EditImage or PatchType.Include))
                return null;
            if (!lists.TryGetValue(kind, out var list))
                lists[kind] = list = [];
            list.Add(patch);
        }
        return new(lists.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()));
    }

    public T[] GetCandidates(PatchType type) => this.Candidates.TryGetValue(type, out var result) ? result : [];

    /// <summary>Reuse a grouping only for the identical live, ordered selection. An external or reordered selection uses native sorting.</summary>
    public T[][]? TryGetGroups(PatchType type, T[] selected, Func<T, int> priority, Func<T, string> modId)
    {
        if (type is not (PatchType.EditData or PatchType.EditImage or PatchType.EditMap) || selected.Length == 0)
            return null;

        lock (this.GroupGate)
        {
            if (this.Groups.TryGetValue(type, out var entry) && SameSelection(entry.Selected, selected))
            {
                AssetDispatchOptimization.GroupHit();
                return entry.Edits;
            }

            // Require a subsequence of the structural candidates, so Harmony-provided, reordered
            // or newly registered patches can never reuse a plan based on a different membership.
            T[] candidates = this.GetCandidates(type);
            int index = 0;
            foreach (T candidate in candidates)
            {
                if (ReferenceEquals(candidate, selected[index]) && ++index == selected.Length)
                    break;
            }
            if (index != selected.Length)
                return null;

            List<T[]> groups = [];
            List<T> group = [];
            string? lastMod = null;
            foreach (T patch in selected.OrderBy(priority)) // stable sort, identical tie handling to native
            {
                string current = modId(patch);
                if (current != lastMod && group.Count > 0)
                {
                    groups.Add(group.ToArray());
                    group.Clear();
                }
                lastMod = current;
                group.Add(patch);
            }
            if (group.Count > 0)
                groups.Add(group.ToArray());

            // Never mutate an old grouping: SMAPI can retain its deferred edit callbacks.
            var result = groups.ToArray();
            this.Groups[type] = new(selected.ToArray(), result);
            AssetDispatchOptimization.GroupBuilt();
            return result;
        }
    }

    private static bool SameSelection(T[] left, T[] right)
    {
        if (left.Length != right.Length)
            return false;
        for (int i = 0; i < left.Length; i++)
            if (!ReferenceEquals(left[i], right[i]))
                return false;
        return true;
    }
}

/// <summary>Native loader and editor locale predicates, with lazy per-request localized default probing.</summary>
internal static class AssetPatchSelection
{
    // Only a native result carries this private ownership marker. Other enumerables, including
    // arrays supplied by third-party hooks, are copied just as they were before F04.
    private sealed class OwnedSelection<T>(T[] items) : IEnumerable<T>
    {
        public T[] Items { get; } = items;
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)this.Items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    public static IEnumerable<T> Own<T>(T[] items) => new OwnedSelection<T>(items);

    public static T[] Materialize<T>(IEnumerable<T> items)
        => AssetDispatchOptimization.Enabled && items is OwnedSelection<T> owned ? owned.Items : items.ToArray();

    public static T[] SelectLoaders<T>(T[] candidates, string? locale, Func<T, bool> ready, Func<T, string?> targetLocale, Func<bool> skipLocalizedDefault)
    {
        List<T>? result = null;
        bool? skip = null;
        foreach (T patch in candidates)
        {
            if (!ready(patch))
                continue;
            string? target = targetLocale(patch);
            if (target == null && locale != null && skip == null)
                skip = skipLocalizedDefault();
            bool match = target != null
                ? string.Equals(target, locale, StringComparison.InvariantCultureIgnoreCase)
                : locale == null || skip == false;
            if (match)
                (result ??= []).Add(patch);
        }
        return result?.ToArray() ?? [];
    }

    public static T[] SelectEditors<T>(T[] candidates, string? locale, Func<T, bool> ready, Func<T, string?> targetLocale)
    {
        List<T>? result = null;
        foreach (T patch in candidates)
        {
            if (!ready(patch))
                continue;
            string? target = targetLocale(patch);
            if (target == null || string.Equals(target, locale, StringComparison.InvariantCultureIgnoreCase))
                (result ??= []).Add(patch);
        }
        return result?.ToArray() ?? [];
    }
}

/// <summary>Only exact native patch classes are eligible for structural dispatch and grouping.</summary>
internal sealed class TargetDispatchPlan
{
    public AssetPatchPlan<IPatch> Plan { get; }
    public LoadPatch[] Loaders { get; }

    private TargetDispatchPlan(AssetPatchPlan<IPatch> plan)
    {
        this.Plan = plan;
        this.Loaders = plan.GetCandidates(PatchType.Load).Cast<LoadPatch>().ToArray();
    }

    public static TargetDispatchPlan? TryBuild(IReadOnlyCollection<IPatch> patches)
    {
        var plan = AssetPatchPlan<IPatch>.TryBuild(patches, patch => patch.Type, patch => patch.Type switch
        {
            PatchType.Load => patch.GetType() == typeof(LoadPatch),
            PatchType.EditData => patch.GetType() == typeof(EditDataPatch),
            PatchType.EditMap => patch.GetType() == typeof(EditMapPatch),
            PatchType.EditImage => patch.GetType() == typeof(EditImagePatch),
            PatchType.Include => patch.GetType() == typeof(IncludePatch),
            _ => false
        });
        return plan == null ? null : new(plan);
    }
}
