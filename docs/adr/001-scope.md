# ADR-0001: Project scope, platform focus, and intentional exclusions

Status: Accepted
Date: 2026-12-07

## Context
PulseCheck is built as a portfolio project to demonstrate cloud and platform engineering practices on Azure. The goal is to avoid spending disproportionate time on application features and instead build a realistic end-to-end platform around a simple workload that naturally generates traffic, metrics, logs, and failure modes.

## Decision
Build a lightweight uptime monitor (minimal API, single-instance worker, and PostgreSQL) as a pretext for an Azure platform managed with Terraform, delivered via GitHub Actions with OIDC on AKS, secured with Workload Identity, Key Vault CSI mounts, and policy rules, and backed by observability, runbooks, and two documented incident postmortems.

The repository will intentionally exclude a web frontend, user authentication, multi-region setups, service meshes, GitOps controllers (Argo CD or Flux), and services beyond the API and worker; these items are deferred to "Next steps" in the README.

## Alternatives considered
- **Complex application or multiple microservices:** Rejected because it increases application coding time beyond the ~10-hour budget without adding platform engineering signal.
- **Building all desired extensions upfront (HTTPS domain, Entra ID DB auth, multi-region/GitOps):** Rejected to keep scope bounded, finishable, and defensible in interviews, while documenting clear follow-up paths.

## Consequences
- Most engineering effort goes into IaC, CI/CD, Kubernetes configuration, identity/policy, monitoring, and operational readiness rather than application code.
- Because the API lacks user authentication, public ingress is restricted to read-only routes (`GET /api/status`), while target management stays internal via port-forwarding.
- Deferred features must be clearly listed under "Next steps" with concrete approaches rather than left vague.