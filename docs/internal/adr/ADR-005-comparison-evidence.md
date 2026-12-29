# ADR-005: One selection for coverage and comparison

**Status:** Proposed · 2026-12-29

Counting targets and then asking each strategy to rediscover them repeats Git
work and lets two different interpretations of a selector produce one report.
The count alone cannot identify which paths or logical keys were compared.

## Decision

Application discovers targets once per configured family and distinct endpoint
within a run. It retains the repository, revisions and ordinal path pairs,
including presence and any known blob IDs. A required selector must match on
at least one side. A head-only invocation validates its selection but never
creates a comparison request. An initial release with a base still compares.

Coverage counts the same selection the strategy consumes:

- Configuration counts files, not keys. OpenAPI additions and removals are
  file findings; shared specifications still go through pinned `oasdiff`.
- JSON Schema roots select JSON files. Explicit paths select the named files.
  Two known equal blob IDs allow one validation, never zero. Missing IDs do
  not establish equality.
- EF lists outer roots, checks every nested selector at directory boundaries,
  and compares each eligible migration source once.
- Definition stores count the union of logical keys. Shared curation files
  are compared by full path without adding a second count.

## Alternatives and consequences

Deduplicating findings after comparison would hide repeated work and could
discard distinct rules. Rejecting overlapping migration roots would exclude
valid configurations. Retaining paired evidence uses memory proportional to
the selection, but does not cache blob contents or reuse observations across
verification runs. Git lookup failures stop the operation before publication.
