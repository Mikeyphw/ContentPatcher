"""Fail qualification if NUnit was missing or any native regression fixture did not pass."""
import sys
import xml.etree.ElementTree as ET

REQUIRED = {
    "IncludeDescendantsPreserveGlobalOrderAndRemoval",
    "SingleConditionUsesNativeInvariantComparer",
    "MultiValueAndEmptyConditionsRetainNativeSemantics",
    "ContextRechecksChangedDynamicDependencies",
    "DependencyMemoInvalidatesOnAliasRegistration",
    "DependencyMemoRetainsExactOrderedSpellingAndRefusesLargeInputs",
    "AdaptiveCacheGrowsAndEvictsLeastRecentlyUsedUnderHardBudget",
    "IncludePlanReplaysNativeHeadersWithFreshPayloads",
    "LexicalTemplatesDontShareMigratedTokens",
    "ConstantSetsPreserveExactCaseAndReuse",
    "QualifiedTimeNormalizationPreservesNativeResults",
    "CpuImageCopiesNeverSharePixels",
    "ConstructorIdentityPreservesOrderLocaleAndDynamicBoundaries",
    "ConstructorIdentityDeclinesOversizeWithoutPoisoningSibling",
    "ConstructorCommonRecipeRebasesAndIsolatesLiveLocals",
    "ConstructorTapeCacheCanReplaceAndRemoveWithoutRetainingWeight",
    "ConstructorJsonIdentityPreservesScalarKindsAndTypedNumbers",
    "RecursiveConstructionReplaysAllActionsWithNativeOrderAndFreshJson",
    "CompiledGraphResolvesForwardAliasesAndCycles",
    "CompiledDispatchPreservesRegistrationOrder",
    "ContextInvalidationTracksOnlyLivePatches",
    "ContextSplitAndFormattingPreserveNativeValues",
    "ContextRevisionNotifiesOnRegistrationChanges",
    "CompiledContextReplaysDependentValuesInNativeOrder",
    "AssetCandidatesPreserveNativeOrderAndRejectUnqualifiedTargets",
    "AssetLoaderSelectionProbesOnlyReadyWildcardAndNeverCachesResult",
    "AssetEditorSelectionRetainsLiveReadinessAndLocaleSemantics",
    "AssetEditGroupingPreservesStablePriorityAndConsecutiveModRuns",
    "AssetEditGroupingRebuildsAfterSelectionChangeAndRejectsExternalOrder",
    "AssetTargetCacheRemovalDropsOldMembership",
    "NativeAssetPlanUsesActualPatchReadinessAndLocale",
    "RegionCopyMatchesOriginalRowsAndNeverSharesStorage",
    "SpanWarpValidationMatchesNativeErrorsAndWhitespace",
    "LiteralFieldGroupQualificationRejectsOversizeAndRetainsNativeCase",
    "ModelMetadataReuseNeverSharesLiveModelData",
    "WarmPixelLeaseCropsAndPreservesMutatedFullCopy",
    "MapLookupScopesDoNotCrossMapsOrNestedPasses",
    "DisabledHookOwnershipAdvertisesNoTargets",
    "NativeHookOwnershipClaimsExactTargetsAndDefensiveSnapshots",
    "ActualNativeContractIsAcceptedByPinnedConsumer",
}

# Only these explicitly runtime-dependent native fixtures are excluded in public PR CI.
if len(sys.argv) == 3 and sys.argv[2] == "--public-reference":
    REQUIRED -= {"ActualNativeContractIsAcceptedByPinnedConsumer", "NativeHookOwnershipClaimsExactTargetsAndDefensiveSnapshots", "ContextRechecksChangedDynamicDependencies", "CpuImageCopiesNeverSharePixels", "ConstructorJsonIdentityPreservesScalarKindsAndTypedNumbers", "RecursiveConstructionReplaysAllActionsWithNativeOrderAndFreshJson", "CompiledContextReplaysDependentValuesInNativeOrder", "NativeAssetPlanUsesActualPatchReadinessAndLocale", "ModelMetadataReuseNeverSharesLiveModelData", "WarmPixelLeaseCropsAndPreservesMutatedFullCopy", "MapLookupScopesDoNotCrossMapsOrNestedPasses"}
elif len(sys.argv) != 2:
    raise SystemExit("Usage: verify_tests.py REPORT [--public-reference]")

root = ET.parse(sys.argv[1]).getroot()
counters = root.find(".//{*}Counters")
if counters is None or int(counters.get("executed", "0")) < len(REQUIRED) or int(counters.get("failed", "0")):
    raise SystemExit("Qualification failed: missing or failed test execution")
passed = {
    row.get("testName", "").split("(")[0].rsplit(".", 1)[-1]
    for row in root.findall(".//{*}UnitTestResult")
    if row.get("outcome") == "Passed"
}
missing = REQUIRED - passed
if missing:
    raise SystemExit("Qualification failed: missing passing native regressions: " + ", ".join(sorted(missing)))
print(f"Verified {counters.get('executed')} executed tests and all {len(REQUIRED)} required native regression methods.")
