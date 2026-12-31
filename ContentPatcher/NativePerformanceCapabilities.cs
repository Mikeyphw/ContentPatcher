using ContentPatcher.Framework.Performance;

namespace ContentPatcher;

/// <summary>Explicit discovery contract for external performance mods; do not infer ownership from mod version.</summary>
public static class NativePerformanceCapabilities
{
    public const int ProtocolVersion = 1;

    public static string[] GetCapabilities() =>
    [
        "include-descendant-index-v1", "include-header-plan-v1", "include-construction-tape-v1", "lexical-template-v1",
        "native-condition-match-v1", "qualified-time-condition-memo-v1", "immutable-context-skip-v1",
        "resolved-dependency-memo-v1", "constant-value-cache-v1", "asset-request-early-exit-v1",
        "compiled-context-dependency-v1", "context-topology-invalidation-v1", "native-split-values-v1", "scoped-token-text-v1",
        "asset-candidate-plan-v1", "asset-edit-group-memo-v1", "asset-typed-dispatch-v1", "asset-locale-probe-skip-v1",
        "data-member-metadata-v1", "data-static-field-groups-v1", "map-tile-lookup-scope-v1", "map-warp-span-v1", "cpu-image-region-copy-v1"
    ];

    public static bool IncludeConstructionEnabled => IncludeConstructionCache.Enabled;

    public static bool ContextCompilationEnabled => ContextCompilation.Enabled;

    public static bool AssetDispatchEnabled => AssetDispatchOptimization.Enabled;

    public static bool PatchBodyOptimizationEnabled => PatchBodyOptimization.Enabled;

    public static bool CpuImageCacheEnabled => CpuImageCache.Enabled;

    public static string GetCacheDiagnostics() =>
        $"lexical={LexicalTemplateCache.Stats()}; include={IncludeHeaderPlans.Stats()}; construction={IncludeConstructionCache.Stats()}; time={NormalizedConditionCache.Stats()}; constants={ConstantValueCache.Stats()}; image={CpuImageCache.Stats()}; dispatch={AssetDispatchOptimization.Stats()}; bodies={PatchBodyOptimization.Stats()}";
}
