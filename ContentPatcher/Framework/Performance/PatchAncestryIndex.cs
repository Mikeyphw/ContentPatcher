using System;
using System.Collections.Generic;
using System.Linq;

namespace ContentPatcher.Framework.Performance;

/// <summary>Indexes registered patch descendants independently of parent registration order.</summary>
internal sealed class PatchAncestryIndex<T>(Func<T, T?> parentOf, IComparer<T> order) where T : class
{
    private readonly Dictionary<T, HashSet<T>> Descendants = new(ReferenceEqualityComparer.Instance);

    public void Add(T patch)
    {
        for (T? parent = parentOf(patch); parent != null; parent = parentOf(parent))
        {
            if (!this.Descendants.TryGetValue(parent, out HashSet<T>? children))
                this.Descendants[parent] = children = new(ReferenceEqualityComparer.Instance);
            children.Add(patch);
        }
    }

    public void Remove(T patch)
    {
        for (T? parent = parentOf(patch); parent != null; parent = parentOf(parent))
        {
            if (this.Descendants.TryGetValue(parent, out HashSet<T>? children))
            {
                children.Remove(patch);
                if (children.Count == 0)
                    this.Descendants.Remove(parent);
            }
        }
    }

    public T[] GetDescendants(T parent)
    {
        return this.Descendants.TryGetValue(parent, out HashSet<T>? children)
            ? children.OrderBy(child => child, order).ToArray()
            : [];
    }
}
