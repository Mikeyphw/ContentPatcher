# Content Patcher fork — CP-F00 / CP-F01

Scope: optimize Content Patcher only. Keep Pathoschild's MIT attribution, original mod ID, assembly and API. The fork baseline is upstream stable CP 2.9.1 at 28e2c6a9199c9de16a643da7de7ce0fc93ed0f5b. Source comparison: Cinderbox-Companion PR #128, alpha.13 commit 53ffcf5664da554221e626cc7345085fe2c97fad.

## Operator setup
The default branch must be main after this setup PR merges. Turn on auto-merge and merge commits; require the strict CP required CI check with administrator enforcement; disable branch deletion and force pushes. The GitHub App cannot configure these administrative settings. On an authorized local gh session after merging:

```sh
gh api -X PATCH repos/Mikeyphw/ContentPatcher -f default_branch=main -F allow_auto_merge=true -F allow_merge_commit=true
gh api -X PUT repos/Mikeyphw/ContentPatcher/branches/main/protection --input - <<'JSON'
{"required_status_checks":{"strict":true,"contexts":["CP required CI"]},"enforce_admins":true,"required_pull_request_reviews":null,"restrictions":null,"allow_force_pushes":false,"allow_deletions":false}
JSON
```

Create a fine-grained PAT scoped only to this fork, with Contents and Pull requests read/write and Administration read (for protection verification), then configure CP_SYNC_TOKEN as an Actions secret using `gh secret set CP_SYNC_TOKEN -R Mikeyphw/ContentPatcher` interactively. Never paste the token into chat. The workflow fails closed if protection cannot be verified. The upstream-mirror branch begins at the pinned stable source and is advanced with the independent workflow token only after ancestry and publication preconditions pass. The scheduled workflow follows stable; run workflow_dispatch with develop=true for a read-only rehearsal. No candidate code is executed by the credential-bearing sync job. The public reference checkout used by CI is pinned; private game references must never be bundled. Desktop compilation/tests do not establish Android compatibility or physical performance.

The sync resolver preserves normal nonoverlapping git merges and narrowly permits additive simple C# using conflicts. Shared algorithm conflicts, protected paths and fork-owned optimization paths changed upstream require review. Pure upstream ContentPatcher version bumps can pass. Reports record base, upstream, candidate tree and resolution blobs. No force push or direct main write. A retained PR is not identical to a verified merged result. Automatic publication of releases is intentionally separate; the release workflow produces a qualified CP-only candidate zip and digest, not a public GitHub release.

## CP-F01 native first slice
Ported alpha.13's pending-safe absent-asset shortcut, exact immutable-provider no-work context guard, and exact immutable single-condition membership fast path. Added native dispatch caching, a pending snapshot hash set, direct ordered recursive Include descendant indexing, an adaptive bounded ordered dependency memo invalidated around registration mutations, and synchronous immutable condition-pair memoization plus literal expected-value reuse. The index registers children even when native parent construction hasn't completed. No delayed patch application, no change to invalidation, no cache of mutable token values. Release manifest keeps the standard UniqueID and switches UpdateKeys to the fork.

CP-F01 follow-up adds bounded adaptive native lexical templates (8 MiB, 4,096 entries), recursive Include header split/name plans (8 MiB, 1,024 entries), exact constant singleton interning (8 MiB, 32,768 entries), qualified literal clock condition normalization (4 MiB, 4,096 entries), and opt-in byte-verified CPU PNG source cache (24 MiB, 512 entries). No GPU texture caching. Each lexical tree is deep-cloned before migration; Include replay keeps native live payloads, migration, validation, local tokens, registration and order. Cache limits are approximate managed weights, not process memory limits. EnableExperimentalCpuImageCache defaults to false; leave it off with raw-image interception mods. NativePerformanceCapabilities exposes protocol version, individual native features and diagnostics for consumers.

Full recursive live construction replacement, custom normalizer caching, and consumer-side Cinderbox/Ultra Smooth capability negotiation remain outstanding. This does not remove or disable third-party Harmony hooks automatically. Do not install this candidate alongside alpha.13 CP-specific hooks or Ultra Smooth CP hooks without checking ownership. Existing tests plus native performance fixtures are CI-qualified only when the required check passes. Run a heavy device session with day transition before claiming runtime qualification.

## Trusted private game-reference qualification

The separate main-only workflow uses the existing read-only `STARDEW_BUILD_REFERENCES_READ_TOKEN` Actions secret to fetch the same pinned `Mikeyphw/StardewBuildReferences` commit used by Cinderbox Performance (36596b49b5b930882cb6c020358a4e151d238ad1), checks SHA256SUMS, builds and runs tests against linux-x64/game, then removes private inputs and compiled copies. No private reference credentials in pull-request CI and no private qualification artifact uploads. The existing public CP required CI check name remains unchanged; public, private, and release qualification now install the NUnit adapter and explicitly verify passing native fixtures in TRX reports (zero-test runs fail). Public reference-only assemblies cannot execute Stardew/SMAPI-dependent fixtures, so those tests have an explicit RequiresGameRuntime category and run only in the full trusted suite. Release packaging additionally requires a successful private qualification for the exact commit being packaged. Verify the trusted workflow after merge.

## Next qualification
Compare baseline and fork with exact same content packs, save, language and config. Capture patch order, token readiness, asset invalidation, resulting data/map/image hashes and diagnostics. Measure cold/warm loads and day transitions independently, including memory and GC; do not infer device speedups from hosted tests.
