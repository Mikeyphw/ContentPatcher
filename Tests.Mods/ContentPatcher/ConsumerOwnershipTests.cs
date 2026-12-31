#if CP_CONSUMER_QUALIFICATION
using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using global::ContentPatcher;
using CinderboxPerformance;
using NUnit.Framework;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
[NonParallelizable]
internal class ConsumerOwnershipTests
{
    [Test]
    [Category("RequiresGameRuntime")]
    public void ActualNativeContractIsAcceptedByPinnedConsumer()
    {
        try
        {
            NativePerformanceCapabilities.InitializeHookOwnership(false);
            Assert.That(CpNativeOwnership.TryCapture(out _, out _), Is.False);
            NativePerformanceCapabilities.InitializeHookOwnership(true);
            Assert.That(CpNativeOwnership.TryCapture(out var targets, out string reason), Is.True, reason);
            Assert.That(targets, Is.EqualTo(NativePerformanceCapabilities.GetOwnedHookTargets()));
            // A synthetic optimizer proves the actual native method/slot identities;
            // the production MVID remains pinned to the audited real Ultra Smooth.
            var fixture = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("UltraSmooth"), AssemblyBuilderAccess.Run);
            var mod = fixture.DefineDynamicModule("Test");
            var type = mod.DefineType(CpNativeOwnership.UltraType, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            foreach (var name in CpNativeOwnership.Slots.SelectMany(s => new[] { s.Prefix, s.Postfix }).Where(n => n != null).Distinct())
                type.DefineMethod(name!, MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            var actual = type.CreateType()!;
            Guid mvid = actual.Module.ModuleVersionId;
            for (int i = 0; i < targets.Length; i++)
            {
                var slot = CpNativeOwnership.Slots[i];
                MethodInfo? prefix = slot.Prefix == null ? null : actual.GetMethod(slot.Prefix);
                MethodInfo? postfix = slot.Postfix == null ? null : actual.GetMethod(slot.Postfix);
                Assert.That(CpNativeOwnership.MatchesRegistration(targets, targets[i], prefix, postfix, false, mvid), Is.True);
                Assert.That(CpNativeOwnership.MatchesRegistration(targets, targets[i], prefix, postfix, false, Guid.Empty), Is.False);
                Assert.That(CpNativeOwnership.MatchesRegistration(targets, targets[i], prefix, postfix, true, mvid), Is.False);
                Assert.That(CpNativeOwnership.MatchesRegistration(targets, targets[(i+1)%targets.Length], prefix, postfix, false, mvid), Is.False);
            }
            NativePerformanceCapabilities.InitializeHookOwnership(false);
            Assert.That(CpNativeOwnership.TryCapture(out _, out _), Is.False);
        }
        finally { NativePerformanceCapabilities.InitializeHookOwnership(false); }
    }
}
#endif
