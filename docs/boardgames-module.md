# Boardgame library boundary

The `Boardgames` module owns the existing catalogue search and loan list, checkout and return operations. Voting and activity scheduling are separate capabilities; neither reads this library catalogue today. The existing `LoanItem` persistence model has no API or workflow to migrate. No new endpoints or lending functionality are introduced.

Checkout uses the Participants-owned `IParticipantEligibility.ExistsAsync` contract, not the Participant entity. It deliberately keeps the existing rule that any existing participant is eligible. Loan history uses an explicit read-only joined projection of borrower identity and game title, including returned loans, with the established display-name rule. It does not expose a Participant entity to callers. Shared EF models and the foreign key's existing participant/year-reset deletion behavior remain transitional.

Checkout changes availability and creates its loan in one SaveChanges; rejected checkout does neither. Return preserves the original loan identity and timestamps and retains history. This does not introduce a concurrent-checkout guarantee absent from the existing code. The module needs no extra service registration: its controller uses existing scoped DI and the Participants contract.

Angular's existing boardgames feature owns its API and types, preserves route, permissions and button behavior, and exposes its component through the public entry. The existing checkout UI currently uses a fixed participant ID; selecting a borrower is separate feature work, not an architecture change.
