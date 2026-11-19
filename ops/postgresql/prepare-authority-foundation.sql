-- Explicit operator prerequisite for the selected database, outside EF and the API.
-- No roles, LOGINs, business accounts, root grants or runtime privileges are provisioned.
BEGIN;
SET LOCAL search_path=pg_catalog,pg_temp;
CREATE EXTENSION IF NOT EXISTS btree_gist WITH SCHEMA public;
DO $extension$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_extension e JOIN pg_namespace n ON n.oid=e.extnamespace
        JOIN pg_roles r ON r.oid=e.extowner WHERE e.extname='btree_gist' AND n.nspname='public'
            AND r.rolname NOT IN ('mega_app_runtime','mega_record_audit_runtime','mega_history_runtime','mega_record_audit_writer')) THEN
        RAISE EXCEPTION 'Unexpected authority extension owner or schema; operator review required.' USING ERRCODE='42501';
    END IF;
END;
$extension$;
COMMIT;
