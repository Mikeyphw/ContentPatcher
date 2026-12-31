using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ContentPatcher.Framework;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.Patches;
using ContentPatcher.Framework.Patches.EditData;
using ContentPatcher.Framework.Performance;
using Microsoft.Xna.Framework;
using NUnit.Framework;
using Pathoschild.Stardew.Common.Utilities;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using xTile;
using xTile.Layers;
using Size = xTile.Dimensions.Size;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
internal class PatchBodyTests
{
    [Test]
    public void RegionCopyMatchesOriginalRowsAndNeverSharesStorage()
    {
        int[] pixels = Enumerable.Range(0, 30).ToArray();
        var crop = PatchBodyOptimization.CopyRegion(pixels, 6, 5, 2, 1, 3, 3);
        Assert.That(crop, Is.EqualTo(new[] { 8, 9, 10, 14, 15, 16, 20, 21, 22 }));
        crop[0] = -1;
        Assert.That(pixels[8], Is.EqualTo(8));
        Assert.That(PatchBodyOptimization.CanCrop(6, 5, 0, 0, 6, 5), Is.False);
        Assert.That(PatchBodyOptimization.CanCrop(6, 5, int.MaxValue, 0, 2, 1), Is.False);
        Assert.That(PatchBodyOptimization.CanCrop(6, 5, 0, 0, 0, 1), Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() => PatchBodyOptimization.CopyRegion(pixels, 6, 5, 5, 4, 2, 1));
    }

    [Test]
    public void SpanWarpValidationMatchesNativeErrorsAndWhitespace()
    {
        string?[] cases = [null, "", "1 2 Town 3 4", "-1 0 Town -3 4", "1  2 Town 3 4", "1 2 Town 3 4 ", "1 2 \t 3 4",
            "1 2 Town 3 +4", "1 2 Town 3 \t4", "2147483648 2 Town 3 4", "1 2 Town 3 -", "1 2 Town 3 4 5", "١ 2 Town 3 4"];
        foreach (string? warp in cases)
        {
            bool expected = NativeWarp(warp, out string? nativeError);
            bool actual = PatchBodyOptimization.ValidateWarp(warp, out string? error);
            Assert.That(actual, Is.EqualTo(expected), warp);
            Assert.That(error, Is.EqualTo(nativeError), warp);
        }
    }

    private static bool NativeWarp(string? warp, out string? error)
    {
        error = null;
        if (warp == null) error = "warp cannot be null";
        else
        {
            string[] parts = warp.Split(' ');
            if (parts.Length != 5) error = "must have exactly five fields in the form `fromX fromY toMap toX toY`.";
            else
            {
                foreach (string part in new[] { parts[0], parts[1], parts[3], parts[4] })
                {
                    if (!int.TryParse(part, out _) || part.Any(ch => !char.IsDigit(ch) && ch != '-'))
                    {
                        error = $"can't parse '{part}' as a tile coordinate number.";
                        break;
                    }
                }
                if (error == null && parts[2].Trim().Length == 0)
                    error = "the map value can't be blank.";
            }
        }
        return error == null;
    }

    [Test]
    public void LiteralFieldGroupQualificationRejectsOversizeAndRetainsNativeCase()
    {
        var path = new LogPathBuilder("test");
        EditDataPatchField Make(string entry, string field) => new(new LiteralString(entry, path), new LiteralString(field, path), null);
        EditDataPatchField[] fields = [Make("A", "first"), Make("b", "second"), Make("a", "third")];
        Assert.That(PatchBodyOptimization.CanGroupFields(fields), Is.True);
        var groups = fields.GroupBy(field => field.EntryKey.Value!, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.That(groups.Select(group => group.Key), Is.EqualTo(new[] { "A", "b" }));
        Assert.That(groups[0].Select(field => field.FieldKey.Value), Is.EqualTo(new[] { "first", "third" }));
        Assert.That(PatchBodyOptimization.CanGroupFields(Enumerable.Repeat(fields[0], 513).ToArray()), Is.False);
    }

    private sealed class Model
    {
        public string Name { get; set; } = "before";
        public int Count = 5;
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void ModelMetadataReuseNeverSharesLiveModelData()
    {
        var a = new Model();
        var b = new Model();
        var first = new ModelKeyValueEditor(a);
        var second = new ModelKeyValueEditor(b);
        Assert.That(first.HasEntry("name"), Is.True);
        Assert.That(PatchBodyOptimization.TryGetMembers(typeof(Model), out var members), Is.True);
        Assert.That(second.HasEntry("NAME"), Is.True);
        Assert.That(PatchBodyOptimization.TryGetMembers(typeof(Model), out var reused), Is.True);
        Assert.That(reused, Is.SameAs(members));
        first.SetEntry("name", "after");
        Assert.That(second.GetEntry("Name"), Is.EqualTo("before"));
        Assert.That(a.Name, Is.EqualTo("after"));
        Assert.That(second.GetEntryType("Count"), Is.EqualTo(typeof(int)));
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void WarmPixelLeaseCropsAndPreservesMutatedFullCopy()
    {
        var colors = Enumerable.Range(0, 12).Select(i => new Color(i, 0, 0)).ToArray();
        var stored = new CpuImageCache.PixelCopy(4, 3, colors);
        var lease = new CpuImageCache.CachedPixelSource(stored);
        var crop = lease.Materialize(new Rectangle(1, 1, 2, 2), true, out var area);
        Assert.That(area, Is.EqualTo(new Rectangle(0, 0, 2, 2)));
        Assert.That(crop.Data, Is.EqualTo(new[] { colors[5], colors[6], colors[9], colors[10] }));
        crop.Data[0] = Color.White;
        Assert.That(stored.Data[5], Is.Not.EqualTo(Color.White));
        var other = new CpuImageCache.CachedPixelSource(stored);
        other.Data[5] = Color.White;
        var full = other.Materialize(new Rectangle(1, 1, 2, 2), true, out area);
        Assert.That(area, Is.EqualTo(new Rectangle(1, 1, 2, 2)));
        Assert.That(full.Data[5], Is.EqualTo(Color.White));
        Assert.That(stored.Data[5], Is.Not.EqualTo(Color.White));
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void MapLookupScopesDoNotCrossMapsOrNestedPasses()
    {
        var first = new Map();
        var second = new Map();
        var a = new Layer("Back", first, new Size(2, 2), new Size(16, 16));
        var b = new Layer("Back", second, new Size(2, 2), new Size(16, 16));
        first.AddLayer(a);
        second.AddLayer(b);
        using (MapTileLookup.Enter(first))
        {
            Assert.That(MapTileLookup.GetLayer(first, "Back"), Is.SameAs(a));
            Assert.That(MapTileLookup.GetLayer(first, "Back"), Is.SameAs(a));
            using (MapTileLookup.Enter(second))
            {
                Assert.That(MapTileLookup.GetLayer(second, "Back"), Is.SameAs(b));
                Assert.That(MapTileLookup.GetLayer(first, "Back"), Is.SameAs(a));
            }
            Assert.That(MapTileLookup.GetLayer(first, "Back"), Is.SameAs(a));
        }
        Assert.That(MapTileLookup.GetLayer(second, "Back"), Is.SameAs(b));
    }
}
