# ADR-004: Offline project boundaries

**Status:** Accepted · 2026-12-15

The CLI must work as a packed tool and as a self-contained executable without taking a build host or CI transport along. Namespace checks on one DLL cannot enforce that boundary once several hosts need the same rules.

## Decision

- `Release.Core` owns values, diagnostics and synchronous policy. It references no project.
- `Release.Application` references Core. It owns use cases, comparison strategies, and narrow contracts for the effects each operation needs.
- `Release.Infrastructure` implements local effects. It owns strict YAML, generated JSON, process lifetime, Git, SSH and filesystem adapters. Its copy of the template and its link to the repository lock are the only embedded instances.
- `Release.Cli` binds arguments, composes adapters and presents results. The libraries ship inside `ISLAMU.Release`, never as independently versioned packages. Production assemblies do not receive friend access.

## Alternatives and consequences

Keeping everything in the host would leave rules coupled to its release cycle and make a caller depend on unrelated effects. A project per command would multiply locks and packaging work without isolating a new trust boundary. Four product projects keep the compiler responsible for inward dependencies. The cost is explicit contracts and distribution verification: check evaluated references, method and signature metadata, resource ownership, packed DLLs and real consumer execution. The build host and any privileged CI driver remain outside the shipped closure. This decision does not change caller-owned signing or grant online access to offline commands.
