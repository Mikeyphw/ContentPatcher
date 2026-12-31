using System.Linq;
using global::ContentPatcher;
using NUnit.Framework;

namespace Pathoschild.Stardew.Tests.Mods.ContentPatcher;

[TestFixture]
[NonParallelizable]
internal class HookOwnershipTests
{
    [Test]
    public void DisabledHookOwnershipAdvertisesNoTargets()
    {
        NativePerformanceCapabilities.InitializeHookOwnership(false);
        Assert.That(NativePerformanceCapabilities.HookOwnershipReady, Is.False);
        Assert.That(NativePerformanceCapabilities.HookOwnershipEnabled, Is.False);
        Assert.That(NativePerformanceCapabilities.GetOwnedHookTargets(), Is.Empty);
    }

    [Test]
    [Category("RequiresGameRuntime")]
    public void NativeHookOwnershipClaimsExactTargetsAndDefensiveSnapshots()
    {
        try
        {
            NativePerformanceCapabilities.InitializeHookOwnership(true);
            Assert.That(NativePerformanceCapabilities.HookOwnershipReady, Is.True);
            var methods = NativePerformanceCapabilities.GetOwnedHookTargets();
            Assert.That(methods.Select(m => m.DeclaringType!.Name + "." + m.Name), Is.EqualTo(new[]
            {
                "ModTokenContext..ctor", "ModTokenContext.UpdateContext", "ModTokenContext.GetContexts",
                "Condition.UpdateContext", "PatchManager.UpdateContext", "PatchManager.OnAssetRequested", "EditImagePatch.LoadSourceImage"
            }));
            Assert.That(methods.All(m => m.Module.Assembly == typeof(NativePerformanceCapabilities).Assembly), Is.True);
            methods[0] = methods[1];
            Assert.That(NativePerformanceCapabilities.GetOwnedHookTargets()[0].Name, Is.EqualTo(".ctor"));
        }
        finally { NativePerformanceCapabilities.InitializeHookOwnership(false); }
    }
}
