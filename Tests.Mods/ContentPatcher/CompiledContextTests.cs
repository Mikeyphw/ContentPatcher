using System;
using System.Linq;
using ContentPatcher.Framework;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.Performance;
using ContentPatcher.Framework.Tokens;
using ContentPatcher.Framework.Tokens.ValueProviders;
using NUnit.Framework;
using Pathoschild.Stardew.Common.Utilities;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
internal class CompiledContextTests
{
    [Test]
    public void CompiledGraphResolvesForwardAliasesAndCycles()
    {
        var direct = new InvariantDictionary<IInvariantSet>
        {
            ["first"] = new InvariantSet("alias"),
            ["later"] = new InvariantSet("Season", "first")
        };
        var graph = CompiledDynamicDependencies.TryBuild(direct, name => name == "alias" ? "later" : name, _ => null)!;
        Assert.That(graph.GetDependencies("first").Contains("Season"), Is.True);
        Assert.That(graph.GetDependencies("first").Contains("later"), Is.True);
        Assert.That(graph.GetDependents("season")!.SetEquals(new InvariantSet("first", "later")), Is.True);
        Assert.That(graph.Interdependent.SetEquals(new InvariantSet("first", "later")), Is.True);
        Assert.That(CompiledDynamicDependencies.TryBuild(direct, name => name, _ => null, edgeBudget: 1), Is.Null);
    }

    [Test]
    public void CompiledDispatchPreservesRegistrationOrder()
    {
        string[] items = ["a:1", "b:1", "c:1", "a:2", "d:1", "e:1", "f:1", "b:2", "g:1", "h:1"];
        var dispatch = new OrderedDependencyDispatch<string>(items, item => item.Split(':')[0]);
        foreach (IInvariantSet names in new[] { new InvariantSet("B", "a"), new InvariantSet("h", "f", "c", "b", "a") })
            Assert.That(dispatch.Select(names), Is.EqualTo(items.Where(item => names.Contains(item.Split(':')[0]))));
    }

    [Test]
    public void ContextInvalidationTracksOnlyLivePatches()
    {
        var index = new DependencyInvalidationIndex<object, object>();
        object first = new(), second = new(), a = new(), b = new(), c = new();
        Assert.That(index.Track(first, a), Is.True);
        Assert.That(index.Track(first, b), Is.False);
        Assert.That(index.Track(second, c), Is.True);
        index.MarkDirty(first);
        index.MarkDirty(first);
        Assert.That(index.Untrack(first, a), Is.False);
        Assert.That(index.TakeDirty(), Is.EqualTo(new[] { first }));
        Assert.That(index.GetPatches(first), Is.EqualTo(new[] { b }));
        index.MarkDirty(first);
        Assert.That(index.Untrack(first, b), Is.True);
        Assert.That(index.TakeDirty(), Is.Empty);
        Assert.That(index.GetPatches(second), Is.EqualTo(new[] { c }));
    }

    [Test]
    public void ContextSplitAndFormattingPreserveNativeValues()
    {
        const string raw = " a , B, A, , c ";
        IInvariantSet expected = InvariantSets.From(raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        IInvariantSet actual = SplitValueCache.Get(raw);
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(SplitValueCache.Get(raw), Is.SameAs(actual));
        Assert.That(SplitValueCache.Get("  , , "), Is.Empty);
        using var outer = NativeConditionMatch.Enter();
        using var inner = NativeConditionMatch.Enter();
        Assert.That(NativeConditionMatch.FormatValues(actual), Is.EqualTo(string.Join(", ", expected.ToArray())));
        Assert.That(NativeConditionMatch.FormatValues(new InvariantSet("different")), Is.EqualTo("different"));
    }

    [Test]
    public void ContextRevisionNotifiesOnRegistrationChanges()
    {
        var context = new ModTokenContext("pack", new GenericTokenContext(_ => false, () => 1));
        int changes = 0;
        context.DependencyTopologyChanged += _ => changes++;
        long before = context.DependencyRevision;
        context.AddAliasTokenName("alias", "season");
        Assert.That(context.DependencyRevision, Is.EqualTo(before + 1));
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(context.ResolveDependencies(new InvariantSet("alias")).Contains("season"), Is.True);
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void CompiledContextReplaysDependentValuesInNativeOrder()
    {
        int tick = 1;
        var parent = new GenericTokenContext(_ => false, () => tick);
        parent.Save(new Token(new ImmutableValueProvider("season", new InvariantSet("summer"), isMutable: true)));
        var context = new ModTokenContext("pack", parent);
        var log = new LogPathBuilder("test");
        context.AddDynamicToken("first", new TokenString("{{season}}", context, log), []);
        context.AddAliasTokenName("alias", "first");
        context.AddDynamicToken("second", new TokenString("{{alias}}", context, log), []);
        context.UpdateContext(new InvariantSet("season"));
        Assert.That(context.GetValues("second", InputArguments.Empty, true).Contains("summer"), Is.True);
        Assert.That(context.GetTokensWhichAffect("second").Contains("season"), Is.True);
        parent.Save(new Token(new ImmutableValueProvider("season", new InvariantSet("winter"), isMutable: true)));
        tick++;
        context.UpdateContext(new InvariantSet("season"));
        Assert.That(context.GetValues("second", InputArguments.Empty, true).Contains("winter"), Is.True);
    }
}
