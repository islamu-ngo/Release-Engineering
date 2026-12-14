# Dev Journal

> **Purpose**: Capture durable findings — bug root causes, non-obvious cryptographic or CI quirks, external binary behaviors, and major architectural decisions — that should outlive a single session.
>
> **Not for**: Short-term TODOs, tentative ideas, or anything you would not want to read again in six months.

Last Updated: 2026-12-13

---

## 1. Structure

| File | Focus Area |
|---|---|
| [`journal.md`](journal.md) | Chronological stream of durable findings across CLI, sealing, Composite Actions, workflows, and OSS binaries (`git-cliff`, `oasdiff`, `nFPM`, `MinVer`, `Syft`, `Trivy`, `cosign`). |
| [`MAJOR_DECISIONS.md`](MAJOR_DECISIONS.md) | System-wide architectural and security decisions cross-linked to [`docs/internal/adr/`](../../docs/internal/adr/README.md). |
| [`FINDING_TEMPLATE.md`](FINDING_TEMPLATE.md) | Authoritative format for appending new entries. |
| [`PROMOTION_RULES.md`](PROMOTION_RULES.md) | Rules governing when a journal entry graduates to `QUICK_REFERENCE.md`, `SECURITY_MODEL.md`, `GOVERNANCE.md`, or an ADR. |

As the codebase grows across Waves 1–4, domain-specific ledgers (`domains/cli-and-sealing.md`, `domains/actions-and-oidc.md`, `domains/toolchain-and-packaging.md`) can be split out here without breaking `journal.md`.

---

## 2. When to Record a Finding

Append an entry to [`journal.md`](journal.md) when you:

1. Discover a **non-obvious platform quirk** (e.g., GitHub Actions OIDC claim behavior, `ssh-keygen -Y` edge cases across OpenSSH versions, `nFPM` archive determinism, `oasdiff` exit-code nuances).
2. Fix a **bug whose root cause is not obvious from the diff alone**.
3. Confirm or refute an assumption about an upstream OSS binary or NuGet Trusted Publishing behavior.

If the insight sets a **system-wide boundary or invariant**, record it in [`MAJOR_DECISIONS.md`](MAJOR_DECISIONS.md) and author an ADR under [`docs/internal/adr/`](../../docs/internal/adr/README.md).

---

## 3. How to Record a Finding

Follow [`FINDING_TEMPLATE.md`](FINDING_TEMPLATE.md):

- Date prefix in the form `[YYYY-MM-DD Europe/Brussels]`.
- One blank line between entries.
- At least one concrete file path, workflow run, or commit SHA.
- Grounded strictly in observed, verifiable evidence.

---

## 4. Promotion Rules

See [`PROMOTION_RULES.md`](PROMOTION_RULES.md) for when and how entries graduate into primary documentation. Entries are **never deleted** after promotion; annotate them in place with the destination reference.
