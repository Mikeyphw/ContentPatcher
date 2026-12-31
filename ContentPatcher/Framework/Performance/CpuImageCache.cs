using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using Microsoft.Xna.Framework;
using StardewModdingAPI;

namespace ContentPatcher.Framework.Performance;

/// <summary>Optional CPU-only PNG cache. No Texture2D ownership or shared mutable pixel buffers.</summary>
internal static class CpuImageCache
{
    private sealed class Identity { public readonly long Id = Interlocked.Increment(ref NextId); }
    internal sealed record Ticket(long Pack, string Path, string Hash, long Generation);
    internal sealed class PixelCopy(int width, int height, Color[] data) : IRawTextureData
    {
        public int Width { get; } = width;
        public int Height { get; } = height;
        public Color[] Data { get; } = data;
        internal PixelCopy Clone() => new(this.Width, this.Height, (Color[])this.Data.Clone());
    }

    /// <summary>A read lease over private cached pixels. Never exposes the retained buffer.</summary>
    internal sealed class CachedPixelSource(PixelCopy source) : IRawTextureData
    {
        private Color[]? FullCopy;
        public int Width => source.Width;
        public int Height => source.Height;
        public Color[] Data => this.FullCopy ??= (Color[])source.Data.Clone();

        internal PixelCopy Materialize(Rectangle requested, bool allowCrop, out Rectangle area)
        {
            area = requested;
            // If another consumer has already obtained the mutable lease buffer, honour it verbatim.
            if (this.FullCopy == null && allowCrop && PatchBodyOptimization.CanCrop(this.Width, this.Height, requested.X, requested.Y, requested.Width, requested.Height))
            {
                Color[] pixels = PatchBodyOptimization.CopyRegion(source.Data, this.Width, this.Height, requested.X, requested.Y, requested.Width, requested.Height);
                area = new Rectangle(0, 0, requested.Width, requested.Height);
                PatchBodyOptimization.PixelsSkipped(source.Data.LongLength - pixels.LongLength);
                return new PixelCopy(requested.Width, requested.Height, pixels);
            }
            return new PixelCopy(this.Width, this.Height, this.Data);
        }
    }

    /// <summary>Materialize fresh pixels before handing a warm cache hit to SMAPI.</summary>
    public static IRawTextureData Materialize(IRawTextureData data, Rectangle requested, bool allowCrop, out Rectangle area)
    {
        area = requested;
        return data is CachedPixelSource lease ? lease.Materialize(requested, allowCrop && PatchBodyOptimization.Enabled, out area) : data;
    }

    private static readonly object Gate = new();
    private static readonly ConditionalWeakTable<IContentPack, Identity> Identities = new();
    private static readonly AdaptiveCache<Ticket, PixelCopy> Cache = new(24L * 1024 * 1024, 64, 512);
    private static long NextId, Generation;
    public static bool Enabled { get; set; }

    public static bool TryRead(IContentPack pack, string path, out IRawTextureData? data, out Ticket? ticket)
    {
        data = null;
        ticket = null;
        if (!Enabled || pack.GetType().Assembly != typeof(IContentPack).Assembly || !TryFingerprint(pack, path, out string hash))
            return false;
        lock (Gate)
        {
            ticket = new Ticket(Identities.GetValue(pack, _ => new Identity()).Id, path, hash, Generation);
            if (!Cache.TryGet(ticket, out PixelCopy cached))
                return false;
            data = PatchBodyOptimization.Enabled ? new CachedPixelSource(cached) : cached.Clone();
            return true;
        }
    }

    public static void Store(Ticket? ticket, IContentPack pack, string path, IRawTextureData data)
    {
        if (ticket == null || !Enabled
            || data.GetType().Assembly != typeof(IRawTextureData).Assembly
            || data.GetType().FullName != "StardewModdingAPI.Framework.Content.RawTextureData"
            || data.Width <= 0 || data.Height <= 0
            || (long)data.Width * data.Height != data.Data.LongLength
            || data.Data.LongLength > (24L * 1024 * 1024 - 512) / 4
            || !TryFingerprint(pack, path, out string hash) || hash != ticket.Hash)
            return;
        lock (Gate)
        {
            if (ticket.Generation != Generation)
                return;
            Cache.Put(ticket, new PixelCopy(data.Width, data.Height, (Color[])data.Data.Clone()), 512 + 4L * data.Data.LongLength + 2L * path.Length);
        }
    }

    private static bool TryFingerprint(IContentPack pack, string path, out string hash)
    {
        hash = "";
        try
        {
            if (!string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase) || Path.IsPathRooted(path))
                return false;
            string root = Path.GetFullPath(pack.DirectoryPath);
            string fullPath = Path.GetFullPath(Path.Combine(root, path));
            string relative = Path.GetRelativePath(root, fullPath);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return false;
            using var stream = File.OpenRead(fullPath);
            if (stream.Length > 16L * 1024 * 1024)
                return false;
            using var sha = SHA256.Create();
            hash = Convert.ToHexString(sha.ComputeHash(stream));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public static void Reset()
    {
        lock (Gate)
        {
            Generation++;
            Cache.Clear();
        }
    }

    public static string Stats() => Cache.Snapshot().ToString();
}
