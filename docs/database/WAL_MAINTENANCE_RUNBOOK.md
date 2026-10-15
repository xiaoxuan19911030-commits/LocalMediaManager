# SQLite WAL maintenance runbook

This runbook applies to an existing LMM business database. New databases are initialized in WAL mode by the migration tool. Upgrading an existing database does not change its journal mode.

## Before an existing database transition

Schedule a maintenance window and stop LMM and every background task or process that can write to the database. Confirm the actual database path from the active deployment configuration and verify it is on a supported local filesystem. Do not assume a container path, backup, or similarly named database is the active database. Confirm there is sufficient free space for a full consistent backup and temporary SQLite files.

The maintenance utility can detect conflicting SQLite locks, but it cannot prove that every LMM process or external database client has stopped. The `--offline` flag is an operator assertion that services and background writers have been stopped; it is not an automated service shutdown or a complete process inventory.

Before enabling WAL, run `wal-status` and preserve its JSON output. Create a SQLite Backup API backup to a new, timestamped path. The tool refuses to overwrite an existing backup and verifies integrity, foreign keys, and key business table counts. Retain the source database, its sidecars, the backup, and the audit report. Do not copy an active main database file as the sole backup.

## Controlled transition

Only after a separate explicit user approval for the live database transition, and only while the database is offline, run:

```text
dotnet LocalMediaManager.Migration.dll wal-enable --confirm --offline
```

The command uses a non-pooled ReadWrite/Private Cache connection, checks the storage and free-space conditions, requires exclusive access, records an audit report, and verifies the returned journal mode, the SQLite file-header read/write versions (`2/2`), integrity, foreign keys, key table counts, and WAL persistence after reconnect. A failed check stops the transition and preserves the observed state and audit evidence. Do not delete `-wal` or `-shm` files to recover from a failure.

Restart the application only after the command reports `Completed`. Verify `wal-status`, startup, integrity, and representative business data before returning to normal operation. Confirm that committed changes made after the transition remain visible.

## Recovery and rollback

If the transition or post-transition checks fail, stop LMM and all database clients before taking further action. First create and validate a new Backup API snapshot of the latest database state, including any changes made since the transition. Preserve the original database, all `-wal`/`-shm` files, both verified backups, and the audit report for investigation.

Never restore the pre-transition backup directly over a database that may contain newer business data. Reconcile or recover post-transition writes before restoring an older snapshot. A restore must use a complete, integrity-checked database state while services are offline; do not manually delete WAL/SHM files or copy only the main database file. If no safe reconciliation is available, keep the database and sidecars untouched and stop for a data recovery decision.

## Scope and limitations

- This utility does not automatically switch existing databases, stop services, change schema, alter application timeout or retry policy, or delete database sidecars.
- The audit identifies the database path, storage check, journal modes, file-header versions, consistency results, key table counts, backup, and outcome. Protect audit files as operational records.
- WAL compatibility depends on the actual filesystem and deployment. Validate the target NAS filesystem and backup/restore procedure in an isolated environment before approving a production transition.
- A local or isolated HTTP comparison is not production NAS acceptance. The production database remains unchanged until the user separately approves and performs the maintenance procedure.
