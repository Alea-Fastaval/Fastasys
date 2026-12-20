# Activities and Hero Force module boundary pilot

Fastasys is moving toward a modular monolith, not splitting the API or database. This pilot adds one enforceable rule in the existing backend xUnit suite. It does not change application behaviour, move existing types or change how schedule conflicts are handled.

**Rule:** New dependencies in either direction between Activities and Hero Force must use an explicit contract owned by the providing module. Put new feature-owned backend code in `Fastasys.ApiService.Modules.Activities` or `Fastasys.ApiService.Modules.HeroForce`; put the small cross-module surface in the providing module's `Contracts` namespace. A contract exposes the needed facts or operation, not the owning module's EF entities. Activities owns assigned game seats; Hero Force owns assigned shifts. A participant programme can display both without owning either. A shared server rule for schedule conflicts is a follow-up, not part of this test.

## Existing dependencies

Legacy types in the pilot have explicit ownership in `ModuleDependencyTests`. The two existing dependency pairs from Hero Force into activity allocation reads are listed in `ModuleDependencyBaseline.txt`. Adding a different type pair fails CI even in an old file; resolving a pair also fails until its stale exemption is removed. Do not refresh the baseline to make a new PR green. A new reference that repeats the exact same legacy pair is not distinguishable at this level and is reviewed in the PR.

Technically the check reads compiled direct type dependencies with ArchUnitNET. It covers the two named modules and the mapped legacy types only. It does not enforce indirect relationships, ownership of shared DbContext writes, or references from unclassified types in other features. Do not put new pilot code in an unclassified namespace to avoid the boundary. Reviewers check ownership and make sure contracts are narrow. This is intentionally not a general architecture scanner.

The existing Backend - Test job runs the test with the rest of the suite. For a focused local run from the repository root:

```sh
dotnet test --project backend/tests/Fastasys.Tests/Fastasys.Tests.csproj --filter-class '*ModuleDependencyTests'
```
