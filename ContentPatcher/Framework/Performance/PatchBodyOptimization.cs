using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.Patches;

namespace ContentPatcher.Framework.Performance;

/// <summary>Native patch execution optimizations; no live model or map is retained globally.</summary>
internal static class PatchBodyOptimization
{
    public static bool Enabled { get; set; } = true;
    private static readonly AdaptiveCache<Type, Dictionary<string, MemberInfo>> ModelFields = new(4 * 1024 * 1024, 64, 512);
    private static long FieldGroupHits, CroppedPixels, MapLookupHits;

    public static string Stats() => $"models={ModelFields.Snapshot()}; fieldGroups={Interlocked.Read(ref FieldGroupHits)}; skippedPixelCopies={Interlocked.Read(ref CroppedPixels)}; mapLookups={Interlocked.Read(ref MapLookupHits)}";
    public static void GroupHit() => Interlocked.Increment(ref FieldGroupHits);
    public static void PixelsSkipped(long count) => Interlocked.Add(ref CroppedPixels, count);
    public static void MapLookupHit() => Interlocked.Increment(ref MapLookupHits);

    public static bool TryGetMembers(Type type, out Dictionary<string, MemberInfo>? members)
    {
        members = null;
        return Enabled && ModelFields.TryGet(type, out members);
    }

    public static void StoreMembers(Type type, Dictionary<string, MemberInfo> members)
    {
        if (!Enabled || members.Count > 512)
            return;
        long weight = 512;
        foreach (string name in members.Keys)
            weight += 192 + 2L * name.Length;
        ModelFields.Put(type, members, weight);
    }

    public static bool CanGroupFields(EditDataPatchField[] fields)
        => Enabled && fields.Length is >= 2 and <= 512
            && fields.All(field => field.GetType() == typeof(EditDataPatchField)
                && field.EntryKey.GetType() == typeof(LiteralString) && field.EntryKey.IsReady);

    /// <summary>Copy a rectangular row-major region from a private pixel array. No mutation or ownership transfer.</summary>
    public static T[] CopyRegion<T>(T[] source, int width, int height, int x, int y, int regionWidth, int regionHeight)
    {
        if (!CanCrop(width, height, x, y, regionWidth, regionHeight) || (long)width * height != source.LongLength)
            throw new ArgumentOutOfRangeException(nameof(regionWidth));
        T[] result = new T[checked(regionWidth * regionHeight)];
        for (int row = 0; row < regionHeight; row++)
            Array.Copy(source, checked((y + row) * width + x), result, row * regionWidth, regionWidth);
        return result;
    }

    public static bool CanCrop(int width, int height, int x, int y, int regionWidth, int regionHeight)
        => width > 0 && height > 0 && x >= 0 && y >= 0 && regionWidth > 0 && regionHeight > 0
            && (long)x + regionWidth <= width && (long)y + regionHeight <= height
            && (long)regionWidth * regionHeight < (long)width * height;

    /// <summary>Allocation-free success path matching native five-field, space-separated warp validation.</summary>
    public static bool ValidateWarp([NotNullWhen(true)] string? warp, [NotNullWhen(false)] out string? error)
    {
        if (warp == null)
        {
            error = "warp cannot be null";
            return false;
        }
        ReadOnlySpan<char> text = warp.AsSpan();
        Span<Range> fields = stackalloc Range[5];
        int start = 0, count = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i != text.Length && text[i] != ' ')
                continue;
            if (count == fields.Length)
            {
                error = "must have exactly five fields in the form `fromX fromY toMap toX toY`.";
                return false;
            }
            fields[count++] = start..i;
            start = i + 1;
        }
        if (count != 5)
        {
            error = "must have exactly five fields in the form `fromX fromY toMap toX toY`.";
            return false;
        }
        for (int i = 0; i < 5; i++)
        {
            if (i == 2)
                continue;
            ReadOnlySpan<char> part = text[fields[i]];
            bool valid = int.TryParse(part, out _);
            foreach (char ch in part)
                if (!char.IsDigit(ch) && ch != '-')
                    valid = false;
            if (!valid)
            {
                error = $"can't parse '{part.ToString()}' as a tile coordinate number.";
                return false;
            }
        }
        if (text[fields[2]].Trim().Length == 0)
        {
            error = "the map value can't be blank.";
            return false;
        }
        error = null;
        return true;
    }
}
