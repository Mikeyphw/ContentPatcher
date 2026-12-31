using System;
using System.Linq;
using System.Reflection;
using ContentPatcher.Framework;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.Patches;
using ContentPatcher.Framework.Performance;
using NUnit.Framework;
using Pathoschild.Stardew.Common.Utilities;
using StardewModdingAPI;
using StardewModdingAPI.Events;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
internal class AssetDispatchTests
{
    private sealed record Candidate(string Id, PatchType Type, int Priority = 0, string Mod = "pack", bool Qualified = true)
    {
        public bool Ready { get; set; } = true;
        public string? Locale { get; set; }
    }

    private static AssetPatchPlan<Candidate>? Build(params Candidate[] candidates)
        => AssetPatchPlan<Candidate>.TryBuild(candidates, p => p.Type, p => p.Qualified);

    [Test]
    public void AssetCandidatesPreserveNativeOrderAndRejectUnqualifiedTargets()
    {
        Candidate a = new("a", PatchType.EditData), b = new("b", PatchType.Load), c = new("c", PatchType.EditImage),
            d = new("d", PatchType.EditData), e = new("e", PatchType.EditMap);
        var plan = Build(a, b, c, d, e)!;
        Assert.That(plan.GetCandidates(PatchType.EditData), Is.EqualTo(new[] { a, d }));
        Assert.That(plan.GetCandidates(PatchType.Load), Is.EqualTo(new[] { b }));
        Assert.That(plan.GetCandidates(PatchType.EditImage), Is.EqualTo(new[] { c }));
        Assert.That(plan.GetCandidates(PatchType.EditMap), Is.EqualTo(new[] { e }));
        Assert.That(plan.GetCandidates(PatchType.Include), Is.Empty);
        var external = new[] { a, b };
        Assert.That(AssetPatchSelection.Materialize(external), Is.Not.SameAs(external));
        Assert.That(AssetPatchSelection.Materialize(AssetPatchSelection.Own(external)), Is.SameAs(external));
        Assert.That(Build(a, new Candidate("custom", PatchType.EditData, Qualified: false)), Is.Null);
        Assert.That(Build(Enumerable.Repeat(a, AssetPatchPlan<Candidate>.MaximumPatches + 1).ToArray()), Is.Null);
    }

    [Test]
    public void AssetLoaderSelectionProbesOnlyReadyWildcardAndNeverCachesResult()
    {
        Candidate a = new("a", PatchType.Load) { Locale = "FR-fr" };
        Candidate b = new("b", PatchType.Load) { Ready = false };
        Candidate c = new("c", PatchType.Load) { Locale = "" };
        Candidate d = new("d", PatchType.Load);
        int probes = 0;
        bool skip = true;
        bool Probe() { probes++; return skip; }
        Candidate[] Select(string? locale, params Candidate[] candidates)
            => AssetPatchSelection.SelectLoaders(candidates, locale, p => p.Ready, p => p.Locale, Probe);

        Assert.That(Select("fr-FR", a, b, c), Is.EqualTo(new[] { a }));
        Assert.That(probes, Is.Zero);
        Assert.That(Select(null, a, b, c, d), Is.EqualTo(new[] { d }));
        Assert.That(probes, Is.Zero);
        b.Ready = true;
        Assert.That(Select("fr-FR", a, b, c, d), Is.EqualTo(new[] { a }));
        Assert.That(probes, Is.EqualTo(1));
        skip = false;
        Assert.That(Select("fr-FR", a, b, c, d), Is.EqualTo(new[] { a, b, d }));
        Assert.That(probes, Is.EqualTo(2));
        Assert.That(Select("", a, c, d), Is.EqualTo(new[] { c, d }));
    }

    [Test]
    public void AssetEditorSelectionRetainsLiveReadinessAndLocaleSemantics()
    {
        Candidate a = new("a", PatchType.EditData);
        Candidate b = new("b", PatchType.EditData) { Locale = "fr-FR" };
        Candidate c = new("c", PatchType.EditData) { Locale = "" };
        var plan = Build(a, b, c)!;
        Candidate[] Select(string? locale) => AssetPatchSelection.SelectEditors(plan.GetCandidates(PatchType.EditData), locale, p => p.Ready, p => p.Locale);
        Assert.That(Select(null), Is.EqualTo(new[] { a }));
        Assert.That(Select(""), Is.EqualTo(new[] { a, c }));
        Assert.That(Select("FR-fr"), Is.EqualTo(new[] { a, b }));
        a.Ready = false;
        b.Locale = "de-DE";
        Assert.That(Select("fr-FR"), Is.Empty);
        Assert.That(Select("de-de"), Is.EqualTo(new[] { b }));
    }

    [Test]
    public void AssetEditGroupingPreservesStablePriorityAndConsecutiveModRuns()
    {
        Candidate a = new("a", PatchType.EditData, 2, "A"), b = new("b", PatchType.EditData, 1, "B"),
            c = new("c", PatchType.EditData, 1, "A"), d = new("d", PatchType.EditData, 2, "A"),
            e = new("e", PatchType.EditData, 3, "B");
        Candidate[] selected = [a, b, c, d, e];
        var plan = Build(selected)!;
        var groups = plan.TryGetGroups(PatchType.EditData, selected, p => p.Priority, p => p.Mod)!;
        Assert.That(groups.Select(g => string.Join("", g.Select(p => p.Id))), Is.EqualTo(new[] { "b", "cad", "e" }));
        Assert.That(plan.TryGetGroups(PatchType.EditData, selected.ToArray(), p => p.Priority, p => p.Mod), Is.SameAs(groups));
    }

    [Test]
    public void AssetEditGroupingRebuildsAfterSelectionChangeAndRejectsExternalOrder()
    {
        Candidate a = new("a", PatchType.EditMap, 1, "A"), b = new("b", PatchType.EditMap, 1, "B"),
            c = new("c", PatchType.EditMap, 1, "A");
        var plan = Build(a, b, c)!;
        var old = plan.TryGetGroups(PatchType.EditMap, [a, b, c], p => p.Priority, p => p.Mod)!;
        var next = plan.TryGetGroups(PatchType.EditMap, [a, c], p => p.Priority, p => p.Mod)!;
        Assert.That(next.Length, Is.EqualTo(1));
        Assert.That(next[0], Is.EqualTo(new[] { a, c }));
        Assert.That(old.Length, Is.EqualTo(3)); // previously registered deferred callbacks still own their original arrays
        Assert.That(plan.TryGetGroups(PatchType.EditMap, [c, a], p => p.Priority, p => p.Mod), Is.Null);
        Assert.That(plan.TryGetGroups(PatchType.EditMap, [a with { }], p => p.Priority, p => p.Mod), Is.Null);
    }

    [Test]
    public void AssetTargetCacheRemovalDropsOldMembership()
    {
        Candidate a = new("a", PatchType.EditImage), b = new("b", PatchType.EditImage);
        var cache = new AdaptiveCache<string, AssetPatchPlan<Candidate>>(4096, 2, 4);
        var old = Build(a)!;
        cache.Put("Maps/X", old, 100);
        Assert.That(cache.TryGet("Maps/X", out var match), Is.True);
        Assert.That(match.GetCandidates(PatchType.EditImage), Is.EqualTo(new[] { a }));
        cache.Remove("Maps/X"); // same invalidation primitive used by native target add, move and removal
        Assert.That(cache.TryGet("Maps/X", out _), Is.False);
        Assert.That(cache.Snapshot().Weight, Is.Zero);
        var replacement = Build(b)!;
        cache.Put("Maps/X", replacement, 100);
        Assert.That(cache.TryGet("Maps/X", out match), Is.True);
        Assert.That(match.GetCandidates(PatchType.EditImage), Is.EqualTo(new[] { b }));
        Assert.That(old.GetCandidates(PatchType.EditImage), Is.EqualTo(new[] { a }));
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void NativeAssetPlanUsesActualPatchReadinessAndLocale()
    {
        var manifest = Proxy<IManifest>((m, _) => m.Name == "get_UniqueID" ? "Test.Pack" : null);
        var pack = Proxy<IContentPack>((m, _) => m.Name == "get_Manifest" ? manifest : null);
        var path = new LogPathBuilder("asset dispatch");
        LoadPatch Make(int index) => new([index], path, new LiteralString("Data/Test", path), null,
            new LiteralString("data.json", path), (AssetLoadPriority)0, UpdateRate.OnDayStart, null, null, [], pack, null!, null,
            _ => throw new InvalidOperationException("This fixture doesn't resolve a game asset."));
        var a = Make(0);
        var b = Make(1);
        var plan = TargetDispatchPlan.TryBuild(new IPatch[] { a, b })!;
        Assert.That(plan.Loaders, Is.EqualTo(new[] { a, b }));
        var ready = typeof(Patch).GetProperty(nameof(Patch.IsReady))!;
        var locale = typeof(Patch).GetProperty(nameof(Patch.TargetLocale))!;
        ready.SetValue(a, true);
        ready.SetValue(b, true);
        locale.SetValue(b, "fr-FR");
        LoadPatch[] Select(string? lang) => AssetPatchSelection.SelectLoaders(plan.Loaders, lang, p => p.IsReady, p => p.TargetLocale, () => true);
        Assert.That(Select("fr-FR"), Is.EqualTo(new[] { b }));
        Assert.That(Select(null), Is.EqualTo(new[] { a }));
        ready.SetValue(a, false);
        locale.SetValue(b, "de-DE");
        Assert.That(Select("fr-FR"), Is.Empty);
        Assert.That(Select("de-DE"), Is.EqualTo(new[] { b }));
    }

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> invoke) where T : class
    {
        T result = DispatchProxy.Create<T, NativeIncludeTestProxy>();
        ((NativeIncludeTestProxy)(object)result).Handler = invoke;
        return result;
    }
}
