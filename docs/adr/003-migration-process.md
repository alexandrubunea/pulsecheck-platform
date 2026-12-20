# ADR-002: Running Database Migrations Separately from Application Startup

Status: Accepted
Date: 2026-12-20

## Context
The application uses Entity Framework Core with PostgreSQL (`PulseDbContext` over `targets` and `checks`). Running migrations on startup inside `api` or `worker` becomes problematic as soon as multiple replicas or containers start concurrently (lock contention, transient startup failures, and coupling schema lifecycle to runtime processes).

## Decision
EF Core migrations are executed as a separate step (the `migrator` service in `docker-compose.yml`, and a dedicated Job in the cluster), before `api` and `worker` receive traffic or run check cycles.

## Consequences
* **Positive:** Avoids collisions during concurrent multi-instance startup, surfaces migration failures explicitly in the pipeline/job, and allows `api` and `worker` to run with minimal privileges without needing runtime schema-modification permissions.
* **Negative / Risks:** Adds an extra step to orchestration and CI/CD; if the migration job is skipped or fails, applications start against an out-of-sync schema (which is why `/healthz/live` and `/healthz/ready` are kept separate).

## Evolution Path
Keep the migration bundle/executable versioned alongside the application image and run it idempotently before rollout.