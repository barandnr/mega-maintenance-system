# C1-B.2 PostgreSQL Resource Resolution Implementation Plan

> **For agentic workers:** Use superpowers:executing-plans inline, with a fresh whole-branch review at the end. Steps use checkbox syntax for tracking.

**Goal:** Resolve typed resources and installation-opening history from real PostgreSQL records without producing authority.

**Architecture:** A narrow Application `IResourceResolver` consumes `ResourceResolutionRequest` and returns existing `ResourceResolution` cases. Infrastructure uses parameterized EF/Npgsql reads in its own read-only repeatable-read snapshot. Immutable opening context supplements C1-B.1; no production registration is added.

**Tech Stack:** Existing SDK 10.0.404, .NET/EF Core 10.0.15, Npgsql 10.0.3, PostgreSQL 18, xUnit 2.9.3. No dependency upgrade.

**Spec:** User-approved MASTER TASK C1-B.2, `docs/AUTHORIZATION_C1_DESIGN.md` sections 9–11, 13, 17–18, 20, 22 and existing C1-A/B1 implementation documents.

## Global Constraints

- Only C1-B.2. No migration/table/index/ACL, runtime grants, production DI, endpoint, frontend or authority reader changes.
- No Allow, relationship verification, fake association, closed-installation fallback or current-history substitution.
- Preserve half-open recorded periods and composite terminal/resource/revision keys.
- Keep B2.3/B2.5/B2.6 locking and append-only invariants unchanged; C1-C transaction-bound re-resolution remains future work.
- Existing six dirty files were present at entry. User explicitly authorized reviewing and completing them on the existing task branch.
- One final commit: `Implement C1-B.2 PostgreSQL resource resolution`; draft PR only, no merge/deployment.

## Review Focus

- Reader fault injection must preserve actual result schemas; malformed test readers must not masquerade as missing historical references.
- Later installations in a different terminal must not change a previous recorded snapshot.
- Multiple revisions inside one Location TreeVersion must select the final revision, without following current parents.
- Missing or contradictory pinned historical references must fail closed, without weakening DB constraints.
- Cancellation must propagate even after a dependency completes; database errors must not reveal diagnostic data.

### Task 1: Establish current-resource baseline

**Files:** `ResourceResolutionContracts.cs`, `TypedAuthorizationContracts.cs`, `PostgresResourceResolver.cs`, `ResourceResolutionContractTests.cs`, `PostgresResourceResolverTests.cs` in their existing Authorization/test directories.

**Interfaces:** `IResourceResolver.ResolveAsync(ResourceResolutionRequest, CancellationToken) -> Task<ResourceResolution>`; assertions are consistency checks, never authority.

- [x] Reproduce existing resolver/unit tests. Verify actual rows, terminal/asset mismatches, missing/open/closed installations and cross-kind UUID isolation.
- [x] Investigate the two prior failures against existing PostgreSQL constraints and EF reader semantics; fix their causes while preserving fail-closed classification.
- [x] Add any missing current-reference/cancellation tests before changing resolver behavior; run red then green.

### Task 2: Verify and complete historical opening context

**Files:** `PostgresResourceResolver.cs`, `PostgresResourceResolverTests.cs`.

**Interfaces:** Existing `ResolvedRecordContext.InstallationOpening`, `OpeningLocationNode`, `PinnedPositionRevision` carry only opening context. `HistoricalBasis` remains unissued by this authority-free resolver.

- [x] Test recorded opening/midpoint/closure, gaps and subsequent installation in another terminal using synthetic audited writes.
- [x] Test pinned Location TreeVersion (including multiple revisions in one version), exact Position revision, composite identities, missing ancestors and contradictory references using controlled query results only where real constraints prohibit corruption.
- [x] Add failing tests for discovered resolver gaps, implement the smallest fix, and rerun targeted tests.
- [x] Verify optional position, future as-of rejection, read-only isolation, runtime ACL refusal and no current fallback.

### Task 3: Production closure, full quality and delivery

**Files:** `tests/MegaMaintenance.IntegrationTests/BusinessAuthorizationTests.cs`, `docs/AUTHORIZATION_C1_B2_IMPLEMENTATION.md` and this plan.

**Interfaces:** Existing closed production operation catalog/evidence reader and BusinessAccess remain unchanged.

- [x] Verify production DI has neither resolver service registration and all real operations remain denied.
- [x] Run targeted unit/integration tests, `scripts/Test-Backend.ps1`, format verification and `git diff --check`; report actual counts, failures/skips and coverage.
- [x] Perform fresh whole-branch review; reproduce and fix material findings with tests.
- [x] Document resolver map, historical semantics, actual test evidence, ACL/DI closure and C1-B.3/C1-C dependencies.
- [ ] Commit, push task branch, create draft PR and verify Backend/Frontend CI and SonarCloud for exact PR HEAD.
