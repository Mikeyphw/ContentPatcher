using System.Collections.Generic;
using System.Linq;

namespace ContentPatcher.Framework.Performance;

/// <summary>Track live patches by owning context, with coalesced topology invalidations.</summary>
internal sealed class DependencyInvalidationIndex<TContext, TPatch> where TContext : class where TPatch : class
{
    private readonly Dictionary<TContext, HashSet<TPatch>> Patches = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TContext> Dirty = new(ReferenceEqualityComparer.Instance);

    public bool Track(TContext context, TPatch patch)
    {
        bool first = !this.Patches.TryGetValue(context, out var patches);
        if (first)
            this.Patches[context] = patches = new(ReferenceEqualityComparer.Instance);
        patches!.Add(patch);
        return first;
    }

    public bool Untrack(TContext context, TPatch patch)
    {
        if (!this.Patches.TryGetValue(context, out var patches) || !patches.Remove(patch) || patches.Count != 0)
            return false;
        this.Patches.Remove(context);
        this.Dirty.Remove(context);
        return true;
    }

    public void MarkDirty(TContext context)
    {
        if (this.Patches.ContainsKey(context))
            this.Dirty.Add(context);
    }

    public TContext[] TakeDirty()
    {
        TContext[] result = this.Dirty.ToArray();
        this.Dirty.Clear();
        return result;
    }

    public TPatch[] GetPatches(TContext context) => this.Patches.TryGetValue(context, out var patches) ? patches.ToArray() : [];
}
