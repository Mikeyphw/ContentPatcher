using System;
using System.Collections.Generic;
using System.Linq;
using Pathoschild.Stardew.Common.Utilities;

namespace ContentPatcher.Framework.Performance;

/// <summary>Versioned dependency graph for registered dynamic tokens. Never changes native reset/replay ordering.</summary>
internal sealed class CompiledDynamicDependencies
{
    private readonly InvariantDictionary<IInvariantSet> Dependencies;
    private readonly InvariantDictionary<IInvariantSet> Dependents;
    public IInvariantSet Interdependent { get; }

    private CompiledDynamicDependencies(InvariantDictionary<IInvariantSet> dependencies, InvariantDictionary<IInvariantSet> dependents, IInvariantSet interdependent)
    {
        this.Dependencies = dependencies;
        this.Dependents = dependents;
        this.Interdependent = interdependent;
    }

    public IInvariantSet GetDependencies(string name) => this.Dependencies.TryGetValue(name, out var value) ? value : InvariantSets.Empty;
    public IInvariantSet? GetDependents(string name) => this.Dependents.TryGetValue(name, out var value) ? value : null;

    /// <summary>Compile aliases and forward/indirect edges using the current registration topology.
    /// A bounded failure leaves the existing native graph available.</summary>
    public static CompiledDynamicDependencies? TryBuild(InvariantDictionary<IInvariantSet> direct, Func<string, string> alias, Func<string, IInvariantSet?> externalDependencies,
        int edgeBudget = 32768)
    {
        if (direct.Count > 4096 || edgeBudget <= 0)
            return null;

        var forward = new InvariantDictionary<IInvariantSet>();
        var reverse = new InvariantDictionary<MutableInvariantSet>();
        var external = new InvariantDictionary<IInvariantSet>();
        MutableInvariantSet interdependent = [];
        int edges = 0;
        long externalEdges = 0;
        long traversalSteps = 0;

        foreach ((string name, IInvariantSet raw) in direct)
        {
            var visited = new MutableInvariantSet();
            var dependencies = new MutableInvariantSet();
            var queue = new Queue<string>();

            bool RegisterEdge(string dependency)
            {
                if (dependency.Length > 512)
                    return false;
                if (!dependencies.Add(dependency))
                    return true;
                if (++edges > edgeBudget)
                    return false;
                if (!reverse.TryGetValue(dependency, out var dependents))
                    reverse[dependency] = dependents = [];
                dependents.Add(name);
                if (direct.ContainsKey(dependency))
                {
                    interdependent.Add(dependency);
                    interdependent.Add(name);
                }
                return true;
            }

            bool Enqueue(string dependency)
            {
                if (dependency.Length > 512 || ++traversalSteps > 8L * edgeBudget)
                    return false;
                if (visited.Add(dependency))
                    queue.Enqueue(dependency);
                return visited.Count <= edgeBudget;
            }

            foreach (string dependency in raw)
                if (!Enqueue(dependency))
                    return null;

            while (queue.Count > 0)
            {
                string dependency = queue.Dequeue();
                string resolved = alias(dependency);
                // Alias lookup is native single-step lookup; keep the raw name too for diagnostics and old indexes.
                if (!RegisterEdge(dependency) || !RegisterEdge(resolved))
                    return null;
                IInvariantSet? next;
                if (!direct.TryGetValue(resolved, out next))
                {
                    if (!external.TryGetValue(dependency, out next))
                    {
                        next = externalDependencies(dependency);
                        // Do not retain mod-supplied mutable sets; freeze the observed registration metadata.
                        if (next is { Count: > 4096 } || (externalEdges += next?.Count ?? 0) > edgeBudget)
                            return null;
                        next = next == null ? InvariantSets.Empty : new MutableInvariantSet(next).GetImmutable();
                        external[dependency] = next;
                    }
                }
                foreach (string indirect in next)
                    if (!Enqueue(indirect))
                        return null;
            }
            forward[name] = dependencies.GetImmutable();
        }

        var frozen = new InvariantDictionary<IInvariantSet>();
        foreach (var pair in reverse)
            frozen[pair.Key] = pair.Value.GetImmutable();
        return new CompiledDynamicDependencies(forward, frozen, interdependent.GetImmutable());
    }
}

/// <summary>Compile registration-order positions for sparse dynamic value/reset dispatch.
/// Dense updates keep the original linear scan, and dependency order cannot change execution order.</summary>
internal sealed class OrderedDependencyDispatch<T>
{
    private readonly T[] Items;
    private readonly Func<T, string> Name;
    private readonly InvariantDictionary<List<int>> Positions = new();

    public OrderedDependencyDispatch(IEnumerable<T> items, Func<T, string> name)
    {
        this.Items = items.ToArray();
        this.Name = name;
        for (int i = 0; i < this.Items.Length; i++)
        {
            string key = name(this.Items[i]);
            if (!this.Positions.TryGetValue(key, out var list))
                this.Positions[key] = list = [];
            list.Add(i);
        }
    }

    public IEnumerable<T> Select(IInvariantSet affected)
    {
        // For dense selections the native scan avoids a sort and a large temporary list.
        if (affected.Count >= Math.Max(1, this.Positions.Count / 2))
        {
            foreach (T item in this.Items)
                if (affected.Contains(this.Name(item)))
                    yield return item;
            yield break;
        }

        List<int> indexes = [];
        foreach (string name in affected)
            if (this.Positions.TryGetValue(name, out var selected))
                indexes.AddRange(selected);
        indexes.Sort();
        foreach (int index in indexes)
            yield return this.Items[index];
    }
}
