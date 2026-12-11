# MVP pilot D.3 prerequisites

Use this procedure only for the approved local `mega_mvp_pilot` cluster. The SQL checks the cluster identifier, direct offline operator, A2 and C1-A migration history, pilot audit guard, and role state before creating any objects.

1. Verify the data directory and listener against the pilot manifest. Stop that cluster cleanly and make a cold backup in an access-restricted directory. Compare the complete source and backup file lists and SHA-256 values, then run `pg_controldata` and, when enabled, `pg_checksums --check` on the backup.
2. Rehearse from a separate copy of the verified backup. Render the SQL below and send it to PostgreSQL 18 in single-user mode using `postgres --single -D <rehearsal-data-directory> -j mega_mvp_pilot`. Check the exit status, stderr, and resulting schema. Run the A2 HTTPS read checks against that copy on its own loopback port.
3. Stop the pilot cleanly and apply the same rendered input to its verified data directory. Check the output for any PostgreSQL error even when the process exits with zero. The installer commits all three steps as one transaction. If the transaction fails, start the original cluster and diagnose the error before retrying. A second installation after success is rejected.
4. Verify the three rows in `mvp_pilot_migrations.history`, the eight enabled authorization lock triggers, the paired audit completion triggers, and the empty owner-only ledger. Verify the original EF histories and compare the existing users, sessions, grants, resources, receipts, and audit events. Restart the pilot and repeat the authorized terminal, filling-island, and equipment list checks, and the out-of-scope rejection.

Render from the repository root using the fixed local includes. For a Windows caller, send the returned string to the child process's stdin with LF line endings and close stdin.

```powershell
$root = (Resolve-Path -LiteralPath 'ops/postgresql').Path
$sql = [IO.File]::ReadAllText((Join-Path $root 'install-mvp-pilot-d3-prerequisites.sql'))
$sql = [regex]::Replace($sql, '(?m)^\\set ON_ERROR_STOP on\r?\n', '')
foreach ($file in @('inventory-read-audit-install.sql', 'mvp-pilot-inventory-audit-compatibility.sql',
    'mvp-pilot-equipment-ledger-ddl.sql')) {
    $include = '\ir ' + $file
    if ([regex]::Matches($sql, [regex]::Escape($include)).Count -ne 1) { throw "Invalid include $file" }
    $sql = $sql.Replace($include, [IO.File]::ReadAllText((Join-Path $root $file)))
}
if ($sql -match '(?m)^\\') { throw 'Unresolved psql metacommand' }
$stdin = [regex]::Replace(($sql.Trim() -replace '\r\n', "`n"), '\n(?:[ \t]*\n)+', "`n") + "`n`n"
```

The pilot history records this separate installed chain. Continue to use the existing EF history tables for their original migrations. C2b and pilot read receipts each retain their own completion checks and cannot share an audit event. The equipment executor remains a separate `NOLOGIN` role with no object privileges.
