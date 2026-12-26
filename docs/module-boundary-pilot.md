# Activities and Hero Force module boundary pilot

Fastasys is moving toward a modular monolith, not splitting the API or database. The long-term boundary mechanism is ordinary .NET project references, explicit public contracts and [C# `internal` implementation types](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/internal). This follows the compile-time dependency approach in [Microsoft’s .NET architecture guidance](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/architectural-principles). Until modules are extracted from the current API assembly, the existing xUnit suite checks a small namespace boundary using Microsoft's stable Roslyn workspace and compiler APIs. There is no custom compiler analyzer, separate CI stage, or change to the API's build or runtime dependencies.

**Rule:** New dependencies in either direction between Activities and Hero Force must use an explicit contract owned by the providing module. Put new feature-owned backend code in `Fastasys.ApiService.Modules.Activities` or `Fastasys.ApiService.Modules.HeroForce`; put the small cross-module surface in the providing module's `Contracts` namespace. A contract exposes the needed facts or operation, not the owning module's EF entities. Activities owns assigned game seats; Hero Force owns assigned shifts. A participant programme displays both without owning either. A shared server rule for schedule conflicts is a follow-up.

Legacy types have explicit ownership in `backend/tests/Fastasys.Tests/Architecture/ModuleDependencyTests.cs`. The two existing dependency pairs from Hero Force into activity allocation reads are in `ModuleDependencyBaseline.txt`. A new pair fails the test, and a resolved pair fails until its exemption is removed. Do not refresh the baseline to make new code green.

This source-level check uses the real API project's semantic compilation (via [MSBuildWorkspace](https://github.com/dotnet/roslyn/blob/main/src/Workspaces/MSBuild/Core/MSBuild/MSBuildWorkspace.cs)) and covers the two named modules and mapped legacy types only. It is not a general architecture scanner: it cannot enforce runtime reflection, dynamic calls, indirect relationships, ownership of shared DbContext writes or references from unclassified types. Repeating an exact existing dependency pair also needs review. Do not put new pilot code in an unclassified namespace to avoid the boundary.

The existing Backend - Test job runs the checks as part of the test suite. Run locally from the repository checkout with the .NET SDK:

```sh
dotnet test --project backend/tests/Fastasys.Tests/Fastasys.Tests.csproj --filter-class '*ModuleDependencyTests'
```

As we extract modules into their own projects, retire the transitional mappings and enforce access through ordinary C# project references and access modifiers.
