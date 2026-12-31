using System;
using System.Linq;
using System.Reflection;
using ContentPatcher.Framework.Performance;

namespace ContentPatcher;

/// <summary>Explicit discovery contract for external performance mods; do not infer ownership from mod version.</summary>
public static class NativePerformanceCapabilities
{
    public const int ProtocolVersion = 1;

    /// <summary>Version of the startup-only, exact-method ownership contract.</summary>
    public const int HookOwnershipProtocolVersion = 1;

    private static MethodBase[] OwnedHookTargets = [];

    /// <summary>True only after configuration and all exact native targets were resolved.</summary>
    public static bool HookOwnershipReady { get; private set; }

    public static bool HookOwnershipEnabled { get; private set; }

    /// <summary>Return a defensive snapshot. This is an ownership claim, not permission to unpatch unknown handlers.</summary>
    public static MethodBase[] GetOwnedHookTargets() =>
        HookOwnershipReady && HookOwnershipEnabled ? (MethodBase[])OwnedHookTargets.Clone() : [];

    internal static void InitializeHookOwnership(bool enabled)
    {
        HookOwnershipReady = false;
        HookOwnershipEnabled = enabled;
        OwnedHookTargets = [];
        if (!enabled)
            return;
        try
        {
            var assembly = typeof(NativePerformanceCapabilities).Assembly;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            MethodBase Find(string type, string method, int parameters)
            {
                Type declaring = assembly.GetType("ContentPatcher.Framework." + type, throwOnError: true)!;
                return (method == ".ctor"
                    ? declaring.GetConstructors(flags).Cast<MethodBase>()
                    : declaring.GetMethods(flags).Where(p => p.Name == method).Cast<MethodBase>())
                    .Single(p => !p.IsStatic && !p.ContainsGenericParameters && p.GetParameters().Length == parameters);
            }
            // These seven bodies remain authoritative even with optional caches disabled:
            // topology/retired-patch correctness, pending readiness and native image lifetime.
            OwnedHookTargets =
            [
                Find("ModTokenContext", ".ctor", 2),
                Find("ModTokenContext", "UpdateContext", 1),
                Find("ModTokenContext", "GetContexts", 0),
                Find("Conditions.Condition", "UpdateContext", 1),
                Find("PatchManager", "UpdateContext", 3),
                Find("PatchManager", "OnAssetRequested", 2),
                Find("Patches.EditImagePatch", "LoadSourceImage", 5)
            ];
            HookOwnershipReady = true;
        }
        catch
        {
            // Unknown or changed signatures never advertise a partial contract.
            OwnedHookTargets = [];
        }
    }

    public static string[] GetCapabilities() =>
    [
        "include-descendant-index-v1", "include-header-plan-v1", "include-construction-tape-v1", "lexical-template-v1",
        "native-condition-match-v1", "qualified-time-condition-memo-v1", "immutable-context-skip-v1",
        "resolved-dependency-memo-v1", "constant-value-cache-v1", "asset-request-early-exit-v1",
        "compiled-context-dependency-v1", "context-topology-invalidation-v1", "native-split-values-v1", "scoped-token-text-v1",
        "asset-candidate-plan-v1", "asset-edit-group-memo-v1", "asset-typed-dispatch-v1", "asset-locale-probe-skip-v1",
        "data-member-metadata-v1", "data-static-field-groups-v1", "map-tile-lookup-scope-v1", "map-warp-span-v1", "cpu-image-region-copy-v1", "native-hook-ownership-v1"
    ];

    public static bool IncludeConstructionEnabled => IncludeConstructionCache.Enabled;

    public static bool ContextCompilationEnabled => ContextCompilation.Enabled;

    public static bool AssetDispatchEnabled => AssetDispatchOptimization.Enabled;

    public static bool PatchBodyOptimizationEnabled => PatchBodyOptimization.Enabled;

    public static bool CpuImageCacheEnabled => CpuImageCache.Enabled;

    public static string GetCacheDiagnostics() =>
        $"lexical={LexicalTemplateCache.Stats()}; include={IncludeHeaderPlans.Stats()}; construction={IncludeConstructionCache.Stats()}; time={NormalizedConditionCache.Stats()}; constants={ConstantValueCache.Stats()}; image={CpuImageCache.Stats()}; dispatch={AssetDispatchOptimization.Stats()}; bodies={PatchBodyOptimization.Stats()}";
}
