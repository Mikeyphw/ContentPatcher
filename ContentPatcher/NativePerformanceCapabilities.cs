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
        "compiled-context-dependency-v1", "context-topology-invalidation-v1", "native-split-values-v1", "scoped-token-text-v1"
    ];

    public static bool IncludeConstructionEnabled => IncludeConstructionCache.Enabled;

    public static bool ContextCompilationEnabled => ContextCompilation.Enabled;

    public static bool CpuImageCacheEnabled => CpuImageCache.Enabled;

    public static string GetCacheDiagnostics() =>
        $"lexical={LexicalTemplateCache.Stats()}; include={IncludeHeaderPlans.Stats()}; construction={IncludeConstructionCache.Stats()}; time={NormalizedConditionCache.Stats()}; constants={ConstantValueCache.Stats()}; image={CpuImageCache.Stats()}";
}
