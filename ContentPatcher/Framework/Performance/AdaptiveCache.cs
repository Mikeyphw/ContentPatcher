using System;
using System.Collections.Generic;

namespace ContentPatcher.Framework.Performance;

/// <summary>Bounded, thread-safe weighted LRU. Only immutable/private templates may be stored.</summary>
internal sealed class AdaptiveCache<TKey, TValue>(long budget, int initialCapacity, int maximumCapacity) where TKey : notnull
{
    private sealed record Entry(TValue Value, long Weight, LinkedListNode<TKey> Node);
    private readonly object Gate = new();
    private readonly Dictionary<TKey, Entry> Entries = [];
    private readonly LinkedList<TKey> Recency = new();
    private readonly int StartingCapacity = initialCapacity;
    private int Capacity = initialCapacity;
    private long Weight, Hits, Misses, Stores, Evictions, Growths;

    public bool TryGet(TKey key, out TValue value)
    {
        lock (this.Gate)
        {
            if (!this.Entries.TryGetValue(key, out Entry? entry))
            {
                this.Misses++;
                value = default!;
                return false;
            }
            this.Recency.Remove(entry.Node);
            this.Recency.AddLast(entry.Node);
            this.Hits++;
            value = entry.Value;
            return true;
        }
    }

    public void Put(TKey key, TValue value, long weight, bool replace = false)
    {
        if (weight <= 0 || weight > budget)
            return;
        lock (this.Gate)
        {
            if (this.Entries.TryGetValue(key, out Entry? previous))
            {
                if (!replace)
                    return;
                this.Weight -= previous.Weight;
                this.Recency.Remove(previous.Node);
                this.Entries.Remove(key);
            }
            if (this.Entries.Count >= this.Capacity && this.Capacity < maximumCapacity && this.Weight <= budget - weight)
            {
                this.Capacity = Math.Min(maximumCapacity, this.Capacity * 2);
                this.Growths++;
            }
            while (this.Entries.Count >= this.Capacity || this.Weight > budget - weight)
            {
                TKey oldest = this.Recency.First!.Value;
                this.Weight -= this.Entries[oldest].Weight;
                this.Entries.Remove(oldest);
                this.Recency.RemoveFirst();
                this.Evictions++;
            }
            this.Entries.Add(key, new Entry(value, weight, this.Recency.AddLast(key)));
            this.Weight += weight;
            this.Stores++;
        }
    }

    public (int Count, int Capacity, long Weight, long Hits, long Misses, long Stores, long Evictions, long Growths) Snapshot()
    {
        lock (this.Gate)
            return (this.Entries.Count, this.Capacity, this.Weight, this.Hits, this.Misses, this.Stores, this.Evictions, this.Growths);
    }

    public void Remove(TKey key)
    {
        lock (this.Gate)
        {
            if (this.Entries.Remove(key, out Entry? entry))
            {
                this.Weight -= entry.Weight;
                this.Recency.Remove(entry.Node);
            }
        }
    }

    public void Clear()
    {
        lock (this.Gate)
        {
            this.Entries.Clear();
            this.Recency.Clear();
            this.Weight = 0;
            this.Capacity = this.StartingCapacity;
        }
    }
}
