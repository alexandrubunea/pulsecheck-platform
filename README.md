# PulseCheck Platform

PulseCheck is a small uptime monitor (API, worker, and PostgreSQL) used as a pretext to build and operate a complete Azure platform with Terraform, GitHub Actions (OIDC), AKS, identity/policy controls, observability, and documented incident postmortems.

## What This Demonstrates

- **Infrastructure as Code:** Modular Terraform (`infra/modules`, `infra/envs`) across `dev` and `prod` with remote state.
- **CI/CD:** GitHub Actions with OIDC, PR-gated plans, automated `dev` apply, manual `prod` approval, and no long-lived credentials.
- **Kubernetes:** Helm chart on AKS (`Free` tier) with health probes, security contexts, Gateway API read-only exposure, NetworkPolicies, and migration hooks.
- **Identity & Policy:** Workload Identity, Key Vault CSI file mounts, least-privilege RBAC, and Azure/Kubernetes policies with deny effects.
- **Observability & Operations:** OpenTelemetry to Application Insights, Log Analytics/KQL queries, SLO + Terraform alerts, runbooks, and two induced incident postmortems.

## Target Architecture
```mermaid
flowchart LR
  subgraph AKS["AKS Cluster"]
    GW["Gateway API"] --> API["API"]
    API --> PG[("PostgreSQL (Private)")]
    WK["Worker"] --> PG
  end

  Dev["Developer"] -->|"PR & Merge"| GHA["GitHub Actions (OIDC)"]
  GHA -->|"Push image"| ACR["Container Registry"]
  GHA -->|"Helm deploy"| AKS

  API -.->|"CSI + Workload ID"| KV["Key Vault"]
  WK -.->|"CSI + Workload ID"| KV
  AKS -->|"Logs, Metrics & Traces"| MON["Azure Monitor"]

  TF["Terraform"] -.->|Provisions| GHA
  TF -.->|Provisions| ACR
  TF -.->|Provisions| AKS
  TF -.->|Provisions| PG
  TF -.->|Provisions| KV
  TF -.->|Provisions| MON
```
All Azure resources are provisioned by Terraform.

## Roadmap & Status

- [x] Phase 0 – Foundation (Complete)
- [x] Phase 1 – Application (Complete)
- [ ] Phase 2 – Terraform (In progress)
- [ ] Phase 3 – CI/CD (Planned)
- [ ] Phase 4 – Kubernetes (Planned)
- [ ] Phase 5 – Identity, Secrets & Policy (Planned)
- [ ] Phase 6 – Observability (Planned)
- [ ] Phase 7 – Incidents & Polish (Planned)
