using System;
using System.Collections.Generic;
using Pathoschild.Stardew.Common.Utilities;

namespace ContentPatcher.Framework.Performance;

/// <summary>Bounded, context-owned dependency memo, preserving exact ordered spelling of the input.</summary>
internal sealed class ResolvedDependencyMemo
{
    internal readonly record struct Key(int Count, string? A = null, string? B = null, string? C = null,
        string? D = null, string? E = null, string? F = null, string? G = null, string? H = null)
    {
        public long Weight => 160 + 2L * ((A?.Length ?? 0) + (B?.Length ?? 0) + (C?.Length ?? 0)
            + (D?.Length ?? 0) + (E?.Length ?? 0) + (F?.Length ?? 0) + (G?.Length ?? 0) + (H?.Length ?? 0));
    }
    private sealed record Entry(IInvariantSet Result, long Weight, LinkedListNode<Key> Node);
    private readonly Dictionary<Key, Entry> Entries = [];
    private readonly LinkedList<Key> Recency = new();
    private int Capacity = 128;
    private long Weight;
    private int Mutations;
    private const long Budget = 512 * 1024;

    public bool TryGet(IInvariantSet raw, out Key key, out IInvariantSet? result)
    {
        key = new(-1);
        result = null;
        if (this.Mutations != 0 || raw.GetType() != typeof(InvariantSet) || raw.Count > 8)
            return false;
        Key candidate = new(raw.Count);
        int i = 0;
        foreach (string name in raw)
        {
            if (name.Length > 256 || i >= candidate.Count)
                return false;
            candidate = i++ switch
            {
                0 => candidate with { A = name }, 1 => candidate with { B = name }, 2 => candidate with { C = name },
                3 => candidate with { D = name }, 4 => candidate with { E = name }, 5 => candidate with { F = name },
                6 => candidate with { G = name }, _ => candidate with { H = name }
            };
        }
        if (i != candidate.Count)
            return false;
        key = candidate;
        if (!this.Entries.TryGetValue(key, out Entry? entry))
            return false;
        this.Recency.Remove(entry.Node);
        this.Recency.AddLast(entry.Node);
        result = entry.Result;
        return true;
    }

    public void Put(Key key, IInvariantSet result)
    {
        if (this.Mutations != 0 || key.Count < 0 || result.GetType() != typeof(InvariantSet) || result.Count > 64 || this.Entries.ContainsKey(key))
            return;
        long cost = 256 + key.Weight;
        foreach (string value in result)
        {
            if (value.Length > 256)
                return;
            cost += 64 + 2L * value.Length;
        }
        if (cost > Budget)
            return;
        if (this.Entries.Count >= this.Capacity && this.Capacity < 1024 && this.Weight <= Budget - cost)
            this.Capacity = Math.Min(1024, this.Capacity * 2);
        while (this.Entries.Count >= this.Capacity || this.Weight > Budget - cost)
        {
            Key oldest = this.Recency.First!.Value;
            this.Weight -= this.Entries[oldest].Weight;
            this.Entries.Remove(oldest);
            this.Recency.RemoveFirst();
        }
        this.Entries.Add(key, new Entry(result, cost, this.Recency.AddLast(key)));
        this.Weight += cost;
    }

    private sealed class Mutation(ResolvedDependencyMemo owner) : IDisposable
    {
        public void Dispose()
        {
            owner.Clear();
            owner.Mutations--;
        }
    }

    public IDisposable BeginMutation()
    {
        this.Clear();
        this.Mutations++;
        return new Mutation(this);
    }

    public void Clear()
    {
        this.Entries.Clear();
        this.Recency.Clear();
        this.Weight = 0;
        this.Capacity = 128;
    }
}
