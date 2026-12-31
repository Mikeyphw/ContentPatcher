using System.Collections.Generic;
using ContentPatcher.Framework;
using ContentPatcher.Framework.Conditions;
using ContentPatcher.Framework.Performance;
using ContentPatcher.Framework.Tokens;
using ContentPatcher.Framework.Tokens.ValueProviders;
using NUnit.Framework;
using Pathoschild.Stardew.Common.Utilities;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
internal class NativePerformanceTests
{
    private sealed record Node(int Order, Node? Parent = null);

    [Test]
    public void IncludeDescendantsPreserveGlobalOrderAndRemoval()
    {
        var root = new Node(0);
        var branch = new Node(1, root);
        var leaf = new Node(2, branch);
        var sibling = new Node(3, root);
        var other = new Node(4);
        var index = new PatchAncestryIndex<Node>(n => n.Parent, Comparer<Node>.Create((a, b) => a.Order.CompareTo(b.Order)));
        index.Add(leaf); // native Include registration can precede the parent's registration
        index.Add(sibling);
        index.Add(branch);
        index.Add(other);
        Assert.That(index.GetDescendants(root), Is.EqualTo(new[] { branch, leaf, sibling }));
        Assert.That(index.GetDescendants(branch), Is.EqualTo(new[] { leaf }));
        index.Remove(branch);
        Assert.That(index.GetDescendants(root), Is.EqualTo(new[] { leaf, sibling }));
        index.Remove(leaf);
        Assert.That(index.GetDescendants(branch), Is.Empty);
        Assert.That(index.GetDescendants(root), Is.EqualTo(new[] { sibling }));
    }

    [TestCase("c", true)]
    [TestCase("C", true)]
    [TestCase("z", false)]
    public void SingleConditionUsesNativeInvariantComparer(string expected, bool result)
    {
        Assert.That(NativeConditionMatch.Matches(new InvariantSet("a", "b", "c", "d"), new InvariantSet(expected)), Is.EqualTo(result));
    }

    [Test]
    public void MultiValueAndEmptyConditionsRetainNativeSemantics()
    {
        IInvariantSet actual = new InvariantSet("one", "two");
        Assert.That(NativeConditionMatch.Matches(actual, InvariantSet.Empty), Is.False);
        Assert.That(NativeConditionMatch.Matches(actual, new InvariantSet("x", "TWO")), Is.True);
    }

    [Test]
    public void ContextRechecksChangedDynamicDependencies()
    {
        int tick = 1;
        var parent = new GenericTokenContext(_ => false, () => tick);
        parent.Save(new Token(new ImmutableValueProvider("season", new InvariantSet("summer"), isMutable: true)));
        var context = new ModTokenContext("pack", parent);
        var log = new LogPathBuilder("test");
        context.AddDynamicToken("choice", new TokenString("{{season}}", context, log), []);
        context.UpdateContext(new InvariantSet("season"));
        Assert.That(context.GetValues("choice", InputArguments.Empty, true).Contains("summer"), Is.True);
        parent.Save(new Token(new ImmutableValueProvider("season", new InvariantSet("winter"), isMutable: true)));
        tick++;
        context.UpdateContext(new InvariantSet("unrelated"));
        Assert.That(context.GetValues("choice", InputArguments.Empty, true).Contains("summer"), Is.True);
        tick++;
        context.UpdateContext(new InvariantSet("season"));
        Assert.That(context.GetValues("choice", InputArguments.Empty, true).Contains("winter"), Is.True);
    }
}
