-- Run with psql -X as the direct restricted DDL login, before applying and after closing the role window.
\set ON_ERROR_STOP on

BEGIN READ ONLY, ISOLATION LEVEL REPEATABLE READ;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

\ir inventory-read-audit-isolated-target.sql
\ir inventory-read-audit-preflight.sql
\ir authorization-lock-catalog.sql
\ir inventory-read-audit-catalog.sql

SELECT current_database() AS verified_database, current_user AS migration_owner,
    CASE WHEN to_regclass('maintenance."InventoryReadAuditDetails"') IS NULL
        THEN 'ready for migration' ELSE 'installed' END AS inventory_read_audit_state;

COMMIT;
