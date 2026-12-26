# Activities and Hero Force module boundary pilot

Fastasys is moving toward a modular monolith, not splitting the API or database. The long-term boundary mechanism is ordinary .NET project references, explicit public contracts and C# `internal` implementation types. Those give us compiler-enforced dependencies without a dedicated architecture library. Until we progressively extract modules from the current API assembly, this pilot enforces their namespace boundary with a small project-specific [Roslyn diagnostic analyzer](https://learn.microsoft.com/en-us/dotnet/csharp/roslyn-sdk/tutorials/how-to-write-csharp-analyzer-code-fix). No application behaviour, database layout or schedule conflict rule changes.

**Rule:** New dependencies in either direction between Activities and Hero Force must use an explicit contract owned by the providing module. Put new feature-owned backend code in `Fastasys.ApiService.Modules.Activities` or `Fastasys.ApiService.Modules.HeroForce`; put the small cross-module surface in the providing module's `Contracts` namespace. A contract exposes the needed facts or operation, not the owning module's EF entities. Activities owns assigned game seats; Hero Force owns assigned shifts. A participant programme can display both without owning either. A shared server rule for schedule conflicts is a follow-up, not part of this pilot.

## Enforced rules

- **FSA001:** Direct references to another pilot module's internal types fail the normal API build. The analyzer uses the C# compiler's semantic model, not text matching: it sees named and inferred types, generic arguments, aliases and members declared by another module.
- **FSA002:** Remove a legacy exemption when that exact dependency disappears.
- **FSA003:** A missing baseline or obsolete legacy owner mapping fails the build.

Legacy types have explicit ownership in `backend/src/Fastasys.ArchitectureAnalyzers/ModuleBoundaryAnalyzer.cs`. The two existing dependency pairs from Hero Force into activity allocation reads are listed in `backend/src/Fastasys.ApiService/Architecture/ModuleDependencyBaseline.txt`. Do not add exemptions to make new code green. A new reference that repeats the exact same legacy pair is not distinguishable at this level and is reviewed in the PR.

This is a transitional source-level rule for the two named modules and mapped legacy types only. It does not enforce indirect relationships, runtime reflection, dynamic calls, generated code, all implicit compiler operations, ownership of shared DbContext writes or references from unclassified types in other features. Do not put new pilot code in an unclassified namespace to avoid the boundary. Reviewers check ownership and make sure contracts are narrow.

## Tooling and verification

The analyzer uses Microsoft's stable `Microsoft.CodeAnalysis.CSharp` APIs and is referenced as a compiler analyzer only; it is not an application runtime dependency. Roslyn runs through the normal build, locally and in CI. The existing xUnit suite compiles valid and invalid C# fixtures with the actual analyzer. The API build itself verifies the existing boundary.

```sh
dotnet build backend/src/Fastasys.ApiService/Fastasys.ApiService.csproj
dotnet test --project backend/tests/Fastasys.Tests/Fastasys.Tests.csproj --filter-class '*ModuleDependencyTests'
```

As we move code into separate module projects, use explicit project references and access modifiers for boundaries that the C# compiler can enforce directly, and retire corresponding transitional analyzer mappings.
