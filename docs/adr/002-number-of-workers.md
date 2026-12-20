# ADR-001: Running the Worker as a Single Instance

Status: Accepted
Date: 2026-12-20

## Context
In `pulsecheck-platform`, the `worker` service runs a periodic loop (`PeriodicTimer`) that reads due targets from PostgreSQL (`targets`), executes HTTP/DNS checks via `MonitorHelper.LookupAddressAsync`, writes results to `checks`, and updates `LastCheckedAt`. Currently, there is no distributed locking at the database level (e.g., PostgreSQL advisory locks), atomic row claiming (`SKIP LOCKED`), or leader election.

## Decision
The `worker` service will run as a single instance (single replica), both in `docker-compose.yml` and in the initial cluster deployment.

## Consequences
* **Positive:** Eliminates duplicate checks on the same target, write races in `checks`, and noise in the `pulsecheck.checks` / `pulsecheck.check.duration` metrics. Keeps the implementation simple and straightforward to debug.
* **Negative / Risks:** Check availability depends on a single replica; during a worker restart or crash, checks pause until the container comes back up (while the resilient `try/catch` loop in `ExecuteAsync` prevents transient DB failures from stopping the host).

## Evolution Path
If horizontal scaling becomes necessary, an explicit claiming/locking mechanism (e.g., PostgreSQL advisory locks or row-level leases) will be introduced before increasing the replica count.