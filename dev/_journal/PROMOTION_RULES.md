# Journal Promotion Rules

> A journal entry graduates when it stops being a one-time debugging lesson and becomes an invariant, security boundary, or pattern that governs future work.
>
> **Default state**: Entries stay in the journal. Promotion is the exception, not the norm.

Last Updated: 2026-12-13

---

## 1. Promotion Triggers

Promote an entry when **any** of the following is true:

1. **Referenced by >= 2 subsequent journal entries** — the underlying issue or pattern is recurring.
2. **Cited in PR review** as a required correctness or security rule.
3. **Generalizes across multiple consumer repositories** (`Event`, `Configurator`, future ISLAMU projects).
4. **Contradicts or sharpens existing primary documentation** — the authoritative doc must be corrected.

---

## 2. Where to Promote

| Entry Type | Destination | Why |
|---|---|---|
| Hard repository or supply-chain invariant | [`docs/internal/QUICK_REFERENCE.md`](../../docs/internal/QUICK_REFERENCE.md) | Authoritative hard-rule index loaded by contributors and agents |
| Cryptographic, OIDC, or workflow threat boundary | [`docs/internal/SECURITY_MODEL.md`](../../docs/internal/SECURITY_MODEL.md) | Central threat-model and verification authority |
| System-wide architectural or tooling choice | [`MAJOR_DECISIONS.md`](MAJOR_DECISIONS.md) + new ADR under [`docs/internal/adr/`](../../docs/internal/adr/README.md) | Decisions deserve permanent rationale and rejected alternatives |
| Coding or PR workflow convention | [`docs/internal/GOVERNANCE.md`](../../docs/internal/GOVERNANCE.md) | Governance and style home |
| Consumer-visible caveat or verification step | Paired [`docs/public/`](../../docs/public/README.md) guide + internal anchor | Maintains Dual-Documentation Parity |

---

## 3. Promotion Workflow

1. **Draft the promotion** in the destination file in a focused commit or PR, referencing the journal entry by date and title.
2. **Annotate the journal entry in place** — never delete it:
   ```text
   **Promoted -> docs/internal/SECURITY_MODEL.md §<section>** (PR #NNN, YYYY-MM-DD)
   ```
3. **Verify links and hygiene** so no broken cross-references remain.

---

## 4. When NOT to Promote

- The finding is a one-off debugging story that does not apply to future work.
- The workaround is temporary for an upstream bug already fixed in a pending version bump.
- Promoting would duplicate an existing invariant instead of cross-referencing it.
