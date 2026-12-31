using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ContentPatcher.Framework;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.ConfigModels;
using ContentPatcher.Framework.Migrations;
using ContentPatcher.Framework.Patches;
using ContentPatcher.Framework.Performance;
using ContentPatcher.Framework.Tokens;
using ContentPatcher.Framework.Tokens.ValueProviders;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Pathoschild.Stardew.Common.Utilities;
using StardewModdingAPI;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
internal class IncludeConstructionTests
{
    [Test]
    public void ConstructorIdentityPreservesOrderLocaleAndDynamicBoundaries()
    {
        var first = new PatchConfig { Action = "EditMap", Target = "{{Season}}", TargetLocale = "fr-FR", FromFile = "map.tmx" };
        first.When["Season"] = "summer";
        first.MapProperties["first"] = "value";
        first.MapProperties["second"] = "value";
        var a = IncludeConstructionCache.Inspect(first)!.Value;
        Assert.That(a.Candidate.Common, Is.False);
        Assert.That(a.Candidate.Body, Is.True);
        var second = new PatchConfig(first) { TargetLocale = "fr-FR" };
        Assert.That(IncludeConstructionCache.Inspect(second)!.Value.Key, Is.EqualTo(a.Key));
        second.TargetLocale = "en-US";
        Assert.That(IncludeConstructionCache.Inspect(second)!.Value.Key, Is.Not.EqualTo(a.Key));
        second.TargetLocale = "fr-FR";
        second.MapProperties.Clear();
        second.MapProperties["second"] = "value";
        second.MapProperties["first"] = "value";
        Assert.That(IncludeConstructionCache.Inspect(second)!.Value.Key, Is.Not.EqualTo(a.Key));
        second.MapProperties["first"] = "{{Season}}";
        Assert.That(IncludeConstructionCache.Inspect(second)!.Value.Candidate.Body, Is.False);
    }

    [Test]
    public void ConstructorIdentityDeclinesOversizeWithoutPoisoningSibling()
    {
        var huge = new PatchConfig { Action = "Load", Target = new string('x', 150_000), FromFile = "a.png" };
        Assert.That(IncludeConstructionCache.Inspect(huge), Is.Null);
        Assert.That(IncludeConstructionCache.Inspect(new PatchConfig { Action = "Include", FromFile = "nested.json" })!.Value.Candidate.Common, Is.True);
    }

    [Test]
    public void ConstructorCommonRecipeRebasesAndIsolatesLiveLocals()
    {
        var first = new LogPathBuilder("pack", "branch", "patch");
        var locals = new InvariantDictionary<IManagedTokenString> { ["name"] = new LiteralString("value", first.With("LocalTokens", "name")) };
        var recipe = PatchLoader.CompileCommon(first, new PatchLoader.CommonFields(new LiteralString("Data/Example", first.With("Target")), null, null, locals, true, UpdateRate.OnDayStart));
        var next = new LogPathBuilder("other pack", "another branch", "patch");
        var a = recipe(next);
        var b = recipe(next);
        Assert.That(a.Target!.Path, Is.EqualTo(next.With("Target").ToString()));
        Assert.That(a.Target.Raw, Is.EqualTo("Data/Example"));
        Assert.That(a.Target, Is.Not.SameAs(b.Target));
        Assert.That(a.Locals!["name"], Is.Not.SameAs(b.Locals!["name"]));
        a.Locals.Clear();
        Assert.That(b.Locals.Count, Is.EqualTo(1));
        Assert.That(locals.Count, Is.EqualTo(1));
    }

    [Test]
    public void ConstructorTapeCacheCanReplaceAndRemoveWithoutRetainingWeight()
    {
        var cache = new AdaptiveCache<string, string>(40, 2, 4);
        cache.Put("branch", "cold", 20);
        cache.Put("branch", "warm", 30, replace: true);
        Assert.That(cache.TryGet("branch", out var value), Is.True);
        Assert.That(value, Is.EqualTo("warm"));
        Assert.That(cache.Snapshot().Weight, Is.EqualTo(30));
        cache.Remove("branch");
        Assert.That(cache.Snapshot().Weight, Is.Zero);
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void ConstructorJsonIdentityPreservesScalarKindsAndTypedNumbers()
    {
        var patch = new PatchConfig { Action = "EditData", Target = "Data/Test" };
        patch.Entries["x"] = new JValue(1);
        string integer = IncludeConstructionCache.Inspect(patch)!.Value.Key;
        patch.Entries["x"] = new JValue("1");
        Assert.That(IncludeConstructionCache.Inspect(patch)!.Value.Key, Is.Not.EqualTo(integer));
        patch.Entries["x"] = new JValue(1.0);
        Assert.That(IncludeConstructionCache.Inspect(patch)!.Value.Key, Is.Not.EqualTo(integer));
        patch.Entries["x"] = new JObject { ["{{Season}}"] = 1 };
        Assert.That(IncludeConstructionCache.Inspect(patch)!.Value.Candidate.Body, Is.False);
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void RecursiveConstructionReplaysAllActionsWithNativeOrderAndFreshJson()
    {
        bool oldEnabled = IncludeConstructionCache.Enabled;
        IncludeConstructionCache.Reset();
        try
        {
            ContentConfig Root() => new(new SemanticVersion(2, 9, 0), null, null, null, [new PatchConfig { Action = "Include", FromFile = "outer.json" }], null);
            ContentConfig Secondary(params PatchConfig[] changes) => new(null, null, null, null, changes, null);
            int dataVersion = 1;
            ContentConfig Child()
            {
                var data = new PatchConfig { Action = "EditData", Target = "Data/Test" };
                data.Entries["id"] = new JObject { ["value"] = dataVersion };
                data.When["Season"] = "summer";
                var map = new PatchConfig { Action = "EditMap", Target = "Maps/Test" };
                map.MapProperties["A"] = "B";
                var dynamic = new PatchConfig { Action = "EditData", Target = "Data/Dynamic" };
                dynamic.Entries["dynamic"] = new JValue("{{Season}}");
                return Secondary(data, map, dynamic, new PatchConfig { Action = "Load", Target = "Data/Load", FromFile = "load.json" },
                    new PatchConfig { Action = "EditImage", Target = "Maps/Image", FromFile = "image.png" },
                    new PatchConfig { Action = "Include", FromFile = "outer.json" }); // native cycle guard
            }

            var manifest = Proxy<IManifest>((m, _) => m.Name switch { "get_UniqueID" => "Test.Pack", "get_Name" => "Test pack", _ => null });
            var modContent = Proxy<IModContentHelper>((m, args) => m.Name == "Load" ? args![0] switch
            {
                "outer.json" => Secondary(new PatchConfig { Action = "Include", FromFile = "child.json" }, new PatchConfig { Action = "Load", Target = "Data/Last", FromFile = "last.json" }),
                "child.json" => Child(),
                _ => throw new InvalidOperationException("Unexpected include file")
            } : null);
            var pack = Proxy<IContentPack>((m, _) => m.Name switch { "get_Manifest" => manifest, "get_ModContent" => modContent, "ReadJsonFile" => Root(), "HasFile" => true, _ => null });
            var monitor = Proxy<IMonitor>((m, _) => m.ReturnType == typeof(bool) ? false : null);
            var content = new RawContentPack(pack, 0, _ => [new EmptyMigration(2, 9)]);
            Assert.That(content.TryReloadContent(out var error), Is.True, error);
            var generic = new GenericTokenContext(_ => false, () => 1);
            generic.Save(new Token(new ImmutableValueProvider("Season", new InvariantSet("summer"))));
            var context = new ModTokenContext("Test.Pack", generic);
            List<IPatch> registered = [];
            List<DisabledPatch> disabled = [];
            var loader = new PatchLoader(_ => context, patch =>
            {
                // Exercise the real Include.AttemptLoad file validation, loop guard, nested load and registration order.
                // Avoid Game1 initialization in a managed test: supply the fields normally set by UpdateContext.
                if (patch is IncludePatch include)
                {
                    typeof(Patch).GetProperty(nameof(Patch.FromAsset))!.SetValue(include, include.RawFromAsset!.Value);
                    typeof(Patch).GetProperty(nameof(Patch.IsReady))!.SetValue(include, true);
                    typeof(Patch).GetField("FromAssetExistsImpl", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(include, true);
                    include.AttemptLoad();
                }
                registered.Add(patch);
            }, disabled.Add, _ => [], () => registered, patch => registered.Remove(patch), monitor, InvariantSets.Empty, _ => throw new InvalidOperationException("No game asset should be loaded by this fixture"));

            IPatch[] Run(bool enabled)
            {
                IncludeConstructionCache.Enabled = enabled;
                registered.Clear();
                disabled.Clear();
                loader.LoadPatches(content, Root().Changes, null, [], new LogPathBuilder("Test pack"), null).ToArray();
                Assert.That(disabled, Is.Empty);
                return registered.ToArray();
            }
            static string[] Signature(IPatch[] patches) => patches.Select(p => $"{p.Type}|{string.Join(",", p.IndexPath)}|{p.Path}|{p.RawTargetAsset?.Raw}|{p.RawFromAsset?.Raw}|{p.Priority}").ToArray();
            static JToken DataValue(IPatch[] patches)
            {
                var data = patches.OfType<EditDataPatch>().First();
                var records = (EditDataPatchRecord[])typeof(EditDataPatch).GetField("Records", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(data)!;
                return records[0].Value!.Value;
            }

            var native = Run(false);
            Assert.That(native.Select(p => p.Type.ToString()), Does.Contain("EditImage"));
            Assert.That(native.Length, Is.EqualTo(9));
            var cold = Run(true);
            var before = IncludeConstructionCache.ReplayCounts();
            var warm = Run(true);
            var after = IncludeConstructionCache.ReplayCounts();
            Assert.That(Signature(warm), Is.EqualTo(Signature(native)));
            Assert.That(Signature(cold), Is.EqualTo(Signature(native)));
            Assert.That(after.Common - before.Common, Is.GreaterThanOrEqualTo(6));
            Assert.That(after.Body - before.Body, Is.GreaterThanOrEqualTo(5));
            Assert.That(warm[0], Is.Not.SameAs(cold[0]));
            DataValue(cold)["value"] = 999;
            Assert.That(DataValue(warm)["value"]!.Value<int>(), Is.EqualTo(1));
            dataVersion = 2;
            var changed = Run(true);
            Assert.That(DataValue(changed)["value"]!.Value<int>(), Is.EqualTo(2));
        }
        finally
        {
            IncludeConstructionCache.Enabled = oldEnabled;
            IncludeConstructionCache.Reset();
        }
    }

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> invoke) where T : class
    {
        T result = DispatchProxy.Create<T, NativeIncludeTestProxy>();
        ((NativeIncludeTestProxy)(object)result).Handler = invoke;
        return result;
    }

}

public class NativeIncludeTestProxy : DispatchProxy
{
    public Func<MethodInfo, object?[]?, object?> Handler = null!;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => this.Handler(targetMethod!, args);
}
