# Boardgame library boundary

The `Boardgames` module owns catalogue search, borrower lookup, loan history, checkout and return. Voting and activity scheduling are separate and do not read this library catalogue.

The distribution policy gates the loan history and the bounded borrower lookup. Boardgames requests names and IDs through the Participants-owned identity contract; it does not fetch whole participant records. The same eligibility rule applies to search and checkout: any existing participant is eligible. Staff must select an actual search result before checkout.

On PostgreSQL, checkout and return lock the same game row for the duration of their transaction. Availability and the history write commit together, so a second checkout of the same game sees the committed unavailability and receives the existing refusal without creating another loan. Return keeps the original loan identity, borrower and timestamps, including for repeated requests. The shared EF models and the foreign key's existing participant/year-reset deletion behavior remain unchanged.

`LoanItem` remains a persistence model, not an implemented workflow. #376 still needs the library's requirements for item-level handout and return before exposing item actions.
