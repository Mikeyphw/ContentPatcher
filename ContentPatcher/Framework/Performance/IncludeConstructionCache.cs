using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using ContentPatcher.Framework.ConfigModels;
using Newtonsoft.Json.Linq;

namespace ContentPatcher.Framework.Performance;

/// <summary>Ordered constructor tapes for currently reached Include branches. Exact model identity, no live patch objects.
/// Chunks keep useful siblings even if a branch contains an oversized or unsupported payload.</summary>
internal static class IncludeConstructionCache
{
    private sealed class Identity { public readonly long Id = Interlocked.Increment(ref NextId); }
    internal sealed record Key(long Pack, long Migration, string File, int Start);
    internal sealed record Candidate(bool Common, bool Body, long Weight);
    internal sealed record Entry(string Source, long Weight, PatchLoader.ConstructionSlot Slot);
    internal sealed record Chunk(Key Key, Entry?[]? Replay);
    private static readonly ConditionalWeakTable<object, Identity> Identities = new();
    private static readonly AdaptiveCache<Key, Entry?[]> Cache = new(16L * 1024 * 1024, 64, 1024);
    private static long NextId, CompiledSlots, ReplayedCommon, ReplayedBody, Fallbacks;

    internal const int MaxChunk = 32;
    internal static bool Enabled { get; set; } = true;

    internal static Chunk Prepare(RawContentPack pack, string file, int start)
    {
        var key = new Key(Identities.GetValue(pack, _ => new Identity()).Id,
            Identities.GetValue(pack.Migrator, _ => new Identity()).Id, file, start);
        return new Chunk(key, Cache.TryGet(key, out var replay) ? replay : null);
    }

    internal static void Publish(Chunk chunk, Entry?[] slots)
    {
        long weight = 512 + 32L * slots.Length + 2L * chunk.Key.File.Length;
        int useful = 0;
        // Keep smaller siblings when a very large branch would exceed the per-chunk budget.
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { Slot.Committed: true } entry || (entry.Slot.Common == null && entry.Slot.Body == null))
            {
                slots[i] = null;
                continue;
            }
            long entryWeight = entry.Weight;
            if (weight + entryWeight > 2L * 1024 * 1024)
            {
                slots[i] = null;
                continue;
            }
            weight += entryWeight;
            useful++;
        }
        if (useful == 0)
        {
            Cache.Remove(chunk.Key);
            return;
        }
        Interlocked.Add(ref CompiledSlots, useful);
        Cache.Put(chunk.Key, slots, weight, replace: true);
    }

    internal static void RecordReplay(bool common, bool body)
    {
        if (common) Interlocked.Increment(ref ReplayedCommon);
        if (body) Interlocked.Increment(ref ReplayedBody);
        if (!common && !body) Interlocked.Increment(ref Fallbacks);
    }

    internal static (long Common, long Body) ReplayCounts() => (Interlocked.Read(ref ReplayedCommon), Interlocked.Read(ref ReplayedBody));

    public static void Reset() => Cache.Clear();

    public static string Stats() => $"{Cache.Snapshot()}; compiled={Interlocked.Read(ref CompiledSlots)}, common={Interlocked.Read(ref ReplayedCommon)}, body={Interlocked.Read(ref ReplayedBody)}, fallback={Interlocked.Read(ref Fallbacks)}";

    private sealed class UnsupportedModelException : Exception { }

    /// <summary>Exact ordered, typed key of the post-migration native model, without JSON serialization or hashing collisions.</summary>
    private sealed class KeyWriter
    {
        private readonly StringBuilder Buffer = new();
        private const int MaxChars = 128 * 1024;
        private int Nodes;
        private bool ContainsTokens;

        public Candidate Patch(PatchConfig p)
        {
            if (p == null || p.GetType() != typeof(PatchConfig))
                throw new UnsupportedModelException();
            this.ContainsTokens = false;
            this.String(p.Action);
            this.String(p.Target);
            this.String(p.TargetLocale);
            this.String(p.FromFile);
            this.String(p.Enabled);
            this.String(p.Update);
            this.Dictionary(p.LocalTokens, this.String);
            bool common = !this.ContainsTokens;
            this.String(p.LogName);
            this.Dictionary(p.When, this.String);

            this.ContainsTokens = false;
            this.String(p.Priority);
            this.String(p.PatchMode);
            this.Rectangle(p.FromArea);
            this.Rectangle(p.ToArea);
            this.Sequence(p.TextOperations, this.TextOperation);
            this.Dictionary(p.Entries, value => this.Json(value, 0));
            this.Dictionary(p.Fields, fields => this.Dictionary(fields, value => this.Json(value, 0)));
            this.Sequence(p.MoveEntries, this.Move);
            this.Sequence(p.TargetField, this.String);
            this.Dictionary(p.MapProperties, this.String);
            this.Sequence(p.AddNpcWarps, this.String);
            this.Sequence(p.AddWarps, this.String);
            this.Sequence(p.MapTiles, this.Tile);
            return new Candidate(common, !this.ContainsTokens, 2048 + 12L * this.Buffer.Length + 128L * this.Nodes);
        }

        private void String(string? value)
        {
            if (++this.Nodes > 32768 || (value?.Length ?? 0) > MaxChars || this.Buffer.Length > MaxChars - (value?.Length ?? 0) - 16)
                throw new UnsupportedModelException();
            this.Buffer.Append((value?.Length ?? -1).ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
            if (value?.Contains("{{", StringComparison.Ordinal) == true)
                this.ContainsTokens = true;
        }

        private void Sequence<T>(ICollection<T>? values, Action<T> write)
        {
            this.String(values?.Count.ToString(CultureInfo.InvariantCulture));
            if (values != null)
                foreach (T value in values) write(value);
        }

        private void Dictionary<T>(IDictionary<string, T>? values, Action<T> write)
        {
            this.String(values?.Count.ToString(CultureInfo.InvariantCulture));
            if (values != null)
                foreach (var pair in values) { this.String(pair.Key); write(pair.Value); }
        }

        private bool Model(object? value, Type type)
        {
            if (value == null) { this.String(null); return false; }
            if (value.GetType() != type) throw new UnsupportedModelException();
            this.String("+");
            return true;
        }

        private void Rectangle(PatchRectangleConfig? value)
        {
            if (!this.Model(value, typeof(PatchRectangleConfig))) return;
            this.String(value!.X); this.String(value.Y); this.String(value.Width); this.String(value.Height);
        }
        private void Position(PatchPositionConfig? value)
        {
            if (!this.Model(value, typeof(PatchPositionConfig))) return;
            this.String(value!.X); this.String(value.Y);
        }
        private void TextOperation(TextOperationConfig? value)
        {
            if (!this.Model(value, typeof(TextOperationConfig))) return;
            this.String(value!.Operation); this.Sequence(value.Target, this.String);
            this.String(value.Delimiter); this.String(value.Value); this.String(value.Search); this.String(value.ReplaceMode);
        }
        private void Move(PatchMoveEntryConfig? value)
        {
            if (!this.Model(value, typeof(PatchMoveEntryConfig))) return;
            this.String(value!.ID); this.String(value.BeforeId); this.String(value.AfterId); this.String(value.ToPosition);
        }
        private void Tile(PatchMapTileConfig? value)
        {
            if (!this.Model(value, typeof(PatchMapTileConfig))) return;
            this.String(value!.Layer); this.Position(value.Position); this.String(value.SetTilesheet);
            this.String(value.SetIndex); this.Dictionary(value.SetProperties, this.String); this.String(value.Remove);
        }
        private void Json(JToken? token, int depth)
        {
            if (depth > 32) throw new UnsupportedModelException();
            if (token == null) { this.String(null); return; }
            this.String(token.Type.ToString());
            switch (token)
            {
                case JObject obj when token.GetType() == typeof(JObject):
                    this.String(obj.Count.ToString(CultureInfo.InvariantCulture));
                    foreach (var p in obj.Properties()) { this.String(p.Name); this.Json(p.Value, depth + 1); }
                    break;
                case JArray arr when token.GetType() == typeof(JArray):
                    this.String(arr.Count.ToString(CultureInfo.InvariantCulture));
                    foreach (var item in arr) this.Json(item, depth + 1);
                    break;
                case JValue val when token.GetType() == typeof(JValue) &&
                    token.Type is JTokenType.String or JTokenType.Integer or JTokenType.Float or JTokenType.Boolean or JTokenType.Null:
                    this.String(val.Value?.GetType().FullName);
                    this.String(val.Value switch
                    {
                        null => null,
                        double d => BitConverter.DoubleToInt64Bits(d).ToString(CultureInfo.InvariantCulture),
                        float fl => BitConverter.SingleToInt32Bits(fl).ToString(CultureInfo.InvariantCulture),
                        decimal dec => string.Join(",", decimal.GetBits(dec)),
                        string str => str,
                        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                        _ => throw new UnsupportedModelException()
                    });
                    break;
                default: throw new UnsupportedModelException();
            }
        }
        public override string ToString() => this.Buffer.ToString();
    }

    // Fingerprint each live source immediately before constructing it, not before earlier siblings register.
    internal static (string Key, Candidate Candidate)? Inspect(PatchConfig config)
    {
        try { var w = new KeyWriter(); var c = w.Patch(config); return (w.ToString(), c); }
        catch (UnsupportedModelException) { return null; }
    }
}
