using System;
using System.Collections.Generic;
using xTile;
using xTile.Layers;
using xTile.Tiles;

namespace ContentPatcher.Framework.Performance;

/// <summary>Positive lookup memo for one synchronous native tile-edit pass; nested edits get independent scopes.</summary>
internal sealed class MapTileLookup : IDisposable
{
    [ThreadStatic]
    private static MapTileLookup? Current;
    private readonly Map Target;
    private readonly MapTileLookup? Parent;
    private readonly Dictionary<string, Layer> Layers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TileSheet> TileSheets = new(StringComparer.Ordinal);

    private MapTileLookup(Map target)
    {
        this.Target = target;
        this.Parent = Current;
        Current = this;
    }

    public static IDisposable? Enter(Map map) => PatchBodyOptimization.Enabled && map.GetType() == typeof(Map) ? new MapTileLookup(map) : null;

    public static Layer? GetLayer(Map map, string? name)
    {
        if (Current is not { } scope || !ReferenceEquals(scope.Target, map) || name == null)
            return map.GetLayer(name);
        if (scope.Layers.TryGetValue(name, out Layer? layer))
        {
            PatchBodyOptimization.MapLookupHit();
            return layer;
        }
        layer = map.GetLayer(name);
        if (layer != null && scope.Layers.Count < 128)
            scope.Layers.Add(name, layer);
        return layer;
    }

    public static TileSheet? GetTileSheet(Map map, string name)
    {
        if (Current is not { } scope || !ReferenceEquals(scope.Target, map))
            return map.GetTileSheet(name);
        if (scope.TileSheets.TryGetValue(name, out TileSheet? sheet))
        {
            PatchBodyOptimization.MapLookupHit();
            return sheet;
        }
        sheet = map.GetTileSheet(name);
        if (sheet != null && scope.TileSheets.Count < 128)
            scope.TileSheets.Add(name, sheet);
        return sheet;
    }

    public static void ClearCurrent(Map map)
    {
        if (Current is { } scope && ReferenceEquals(scope.Target, map))
        {
            scope.Layers.Clear();
            scope.TileSheets.Clear();
        }
    }

    public void Dispose()
    {
        Current = this.Parent;
        if (this.Parent != null)
            ClearCurrent(this.Parent.Target); // a nested callback may have changed the outer map
    }
}
