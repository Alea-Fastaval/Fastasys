# ADR 001: AnnualCalendar physical persistence ownership

**Date:** 2026-12-28
**Status:** Accepted for the AnnualCalendar pilot (#378).

## Context and decision

AnnualCalendar owns one table with no cross-module foreign keys or write workflows. Extract it into an ordinary .NET project with internal EF entity, context and use cases, with a narrow public contract for the HTTP adapters in the API. Reuse host-owned current grants, effective convention year and Copenhagen date. The new context owns its migrations and history table `__EFMigrationsHistory_AnnualCalendar`. Keep one deployable API, one PostgreSQL database, and the original `annual_calendar_entries` table in its existing schema.

## Alternatives and consequences

A central EF adapter would preserve a single migration stream but retain transitional persistence ownership. Separate schemas or databases would also require a physical table move or introduce transaction complexity unrelated to this pilot. Module-owned migrations make future calendar changes independent of the legacy model; one centrally ordered deployment job must execute both streams and fail before API startup if either fails.

The legacy `AddAnnualCalendar` migration and all historical migration records remain untouched. `TransferAnnualCalendarOwnership` removes the calendar from the legacy snapshot without DDL. `AdoptExistingAnnualCalendar` verifies that the preceding legacy migration and expected table/columns exist; it does not recreate the table. The legacy migration stream runs first even on an empty database. Rolling back the handoff removes the module baseline first, then the legacy ownership marker; neither Down operation drops the table. This is safe only while subsequent module schema changes remain compatible with the earlier application, and any later rollback must undo subsequent module migrations before returning legacy ownership. Never roll back past the historical table-creation migration if retaining its data is required.

AnnualCalendar is not currently an audited entity; preserve existing behavior. For future modules with cross-owner writes, keep the same connection/transaction and atomic audit/rollback semantics, or document another verified equivalent. No generic repository, shared duplicated model or new broker.

## Verification

Run the existing HTTP and grant tests, real PostgreSQL handoff/rollback/identity and concurrent-stamp regressions, both EF model checks and a compiler probe of internal access. The Compose migration target and development startup run both contexts in order. Review generated SQL and CI before deployment.
