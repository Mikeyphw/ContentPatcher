using System.Linq;
using ContentPatcher.Framework;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.ConfigModels;
using ContentPatcher.Framework.Lexing;
using ContentPatcher.Framework.Lexing.LexTokens;
using ContentPatcher.Framework.Performance;
using ContentPatcher.Framework.Tokens;
using ContentPatcher.Framework.Tokens.ValueProviders;
using Microsoft.Xna.Framework;
using NUnit.Framework;
using Pathoschild.Stardew.Common.Utilities;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
internal class NativeCacheTests
{
    [Test]
    public void AdaptiveCacheGrowsAndEvictsLeastRecentlyUsedUnderHardBudget()
    {
        var cache = new AdaptiveCache<string, string>(30, 1, 4);
        cache.Put("a", "a", 10);
        cache.Put("b", "b", 10);
        Assert.That(cache.TryGet("a", out _), Is.True);
        cache.Put("c", "c", 10);
        cache.Put("d", "d", 10);
        Assert.That(cache.TryGet("b", out _), Is.False);
        Assert.That(cache.TryGet("a", out _), Is.True);
        cache.Put("oversize", "", 31);
        Assert.That(cache.Snapshot().Weight, Is.EqualTo(30));
        Assert.That(cache.Snapshot().Growths, Is.GreaterThan(0));
        cache.Clear();
        Assert.That(cache.Snapshot().Count, Is.Zero);
    }

    [Test]
    public void IncludePlanReplaysNativeHeadersWithFreshPayloads()
    {
        static PatchConfig[] Create(string payload)
        {
            var patch = new PatchConfig { Action = "EditData", Target = "Data/A, Data/B, data/a,", FromFile = "a.json, b.json", LogName = "same" };
            patch.When["Season"] = payload;
            return [patch, new PatchConfig { Action = "Include", FromFile = "{{Season}}.json", LogName = "same" }, new PatchConfig { Action = "Include", FromFile = "{{Season}}.json", LogName = "Same" }];
        }

        var expected = PatchLoader.PreparePatchHeaders(Create("spring"), usePlan: false);
        var first = PatchLoader.PreparePatchHeaders(Create("spring"), usePlan: true);
        var second = PatchLoader.PreparePatchHeaders(Create("winter"), usePlan: true);
        Assert.That(first.Select(p => (p.Action, p.Target, p.FromFile, p.LogName)), Is.EqualTo(expected.Select(p => (p.Action, p.Target, p.FromFile, p.LogName))));
        Assert.That(second.Select(p => (p.Action, p.Target, p.FromFile, p.LogName)), Is.EqualTo(expected.Select(p => (p.Action, p.Target, p.FromFile, p.LogName))));
        Assert.That(second[0].When["Season"], Is.EqualTo("winter"));
        Assert.That(first[0].When["Season"], Is.EqualTo("spring"));
        Assert.That(second[0], Is.Not.SameAs(first[0]));
    }

    [Test]
    public void LexicalTemplatesDontShareMigratedTokens()
    {
        const string raw = "{{Random: {{Season}}, a}}";
        var first = (LexTokenToken)Lexer.Instance.ParseBits(raw, impliedBraces: false).Single();
        string expected = first.ToString();
        first.MigrateTo("Changed", null);
        var second = (LexTokenToken)Lexer.Instance.ParseBits(raw, impliedBraces: false).Single();
        Assert.That(second.ToString(), Is.EqualTo(expected));
        Assert.That(second, Is.Not.SameAs(first));
        second.InputArgs!.MigrateTo([new LexTokenLiteral("changed")]);
        Assert.That(Lexer.Instance.ParseBits(raw, impliedBraces: false).Single().ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void ConstantSetsPreserveExactCaseAndReuse()
    {
        var first = InvariantSets.FromCaseSensitiveValue("CustomValue");
        Assert.That(InvariantSets.FromCaseSensitiveValue("CustomValue"), Is.SameAs(first));
        Assert.That(InvariantSets.FromCaseSensitiveValue("customvalue").Single(), Is.EqualTo("customvalue"));
        Assert.That(first.Single(), Is.EqualTo("CustomValue"));
        Assert.That(InvariantSets.FromValue("TRUE"), Is.SameAs(InvariantSets.True));
    }

    [Test]
    public void QualifiedTimeNormalizationPreservesNativeResults()
    {
        var token = new Token(new TimeValueProvider(null!));
        Assert.That(token.HasNativeTimeNormalizer, Is.True);
        Assert.That(new Token(new ImmutableValueProvider("test", new InvariantSet("x"))).HasNativeTimeNormalizer, Is.False);
        var literal = new LiteralString("00600, 25", new LogPathBuilder("test"));
        var expected = literal.SplitValuesUnique(token.NormalizeValue);
        var first = NormalizedConditionCache.Get(literal.Value, () => literal.SplitValuesUnique(token.NormalizeValue));
        var second = NormalizedConditionCache.Get(literal.Value, () => throw new System.Exception("Unexpected cache miss"));
        Assert.That(first, Is.EqualTo(expected));
        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void CpuImageCopiesNeverSharePixels()
    {
        var original = new CpuImageCache.PixelCopy(1, 1, [Color.Red]);
        var first = original.Clone();
        first.Data[0] = Color.Blue;
        Assert.That(original.Clone().Data[0], Is.EqualTo(Color.Red));
        Assert.That(first.Data[0], Is.EqualTo(Color.Blue));
    }
}
