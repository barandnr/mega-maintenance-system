using Npgsql;

namespace PostgresNativeVerifier;

internal static class VerifierAcl
{
    private const string PermissionDenied = PostgresErrorCodes.InsufficientPrivilege;

    internal static int Verify(VerifierFixture fixture)
    {
        Checks.Require(Equals(true, VerifierFixture.Scalar(fixture.Admin, ExactGrants)), "Scratch ACL manifest drifted.");
        var passed = 1;
        foreach (var role in new[] { VerifierFixture.Executor, VerifierFixture.History, VerifierFixture.Lifecycle,
            VerifierFixture.Observer, VerifierFixture.General })
        {
            using var connection = fixture.Open(role);
            Checks.Require(Equals(true, VerifierFixture.Scalar(connection, """
                SELECT current_user = session_user AND current_user = rolname
                    AND rolcanlogin AND NOT (rolsuper OR rolinherit OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
                    AND NOT has_database_privilege(current_database(), 'CREATE,TEMP')
                    AND NOT EXISTS (SELECT FROM pg_auth_members WHERE member = r.oid OR roleid = r.oid)
                FROM pg_roles r WHERE rolname::text = $1
                """, null, role)), "The scratch login gained ambient privileges.");
            passed++;
            foreach (var (label, sql) in DeniedOutsideOwner)
            {
                RequireDenied(connection, sql, label);
                passed++;
            }
        }

        using var executor = fixture.Open();
        using var lifecycle = fixture.Open(VerifierFixture.Lifecycle);
        using var observer = fixture.Open(VerifierFixture.Observer);
        using var general = fixture.Open(VerifierFixture.General);
        RequireDenied(executor, "SELECT c3a2b_api.fence()", "Executor can fence.");
        RequireDenied(executor, "SELECT c3a2b_api.is_ready()", "Executor can act as observer.");
        RequireDenied(lifecycle, "SELECT c3a2b_api.open_challenge(1::smallint, 2::smallint, '\\x'::bytea)", "Lifecycle can issue.");
        RequireDenied(observer, "SELECT c3a2b_api.verify_and_consume('\\x'::bytea, '\\x'::bytea)", "Observer can consume.");
        RequireDenied(general, "SELECT c3a2b_api.open_challenge(1::smallint, 2::smallint, '\\x'::bytea)", "General login can issue.");
        passed += 5;

        using var transaction = executor.BeginTransaction();
        VerifierFixture.Execute(executor, """
            SET LOCAL search_path = pg_temp, public, c3a2b_native, c3a2b_private, pg_catalog;
            SET LOCAL standard_conforming_strings = off;
            SELECT pg_catalog.set_config('c3a2b.account_id', '9d36348d-0859-4429-8079-0cf7df5fc3f2', true),
                   pg_catalog.set_config('c3a2b.session_id', 'f31e8a04-5e82-42e1-9b9f-be4e30e26822', true)
            """, transaction);
        var attempt = fixture.Challenge(executor, transaction) ?? throw new TestFailure("Hostile session settings broke safe challenge resolution.");
        Checks.Require(attempt.Fields.AccountId != Guid.Parse("9d36348d-0859-4429-8079-0cf7df5fc3f2")
            && attempt.Fields.SessionId != Guid.Parse("f31e8a04-5e82-42e1-9b9f-be4e30e26822")
            && VerifierFixture.Verify(executor, transaction, fixture.Seal(attempt), attempt.Payload),
            "Caller settings altered trusted actor or SQL resolution.");
        transaction.Rollback();
        return passed + 1;
    }

    private static void RequireDenied(NpgsqlConnection connection, string sql, string label)
    {
        try
        {
            VerifierFixture.Execute(connection, sql);
        }
        catch (PostgresException error) when (error.SqlState == PermissionDenied)
        {
            return;
        }
        throw new TestFailure(label);
    }

    private static readonly (string Label, string Sql)[] DeniedOutsideOwner =
    [
        ("Login could read registry key material.", "SELECT key_bytes FROM c3a2b_private.keys"),
        ("Login could alter actor state.", "UPDATE c3a2b_private.actor_sessions SET active = true"),
        ("Login could advance the private nonce.", "SELECT nextval('c3a2b_private.challenge_nonce')"),
        ("Login could invoke raw HMAC.", "SELECT c3a2b_crypto.hmac('\\x'::bytea, '\\x'::bytea, 'sha256')"),
        ("Login could invoke the private comparator.", "SELECT c3a2b_native.equal_tag(NULL::bytea, NULL::bytea)"),
        ("Login could become the verifier owner.", "SET ROLE c3a2b_owner"),
        ("Login could create temporary shadow objects.", "CREATE TEMP TABLE c3a2b_shadow(value text)")
    ];

    // Exact non-owner grants, metadata and defaults for the synthetic verifier namespaces.
    private const string ExactGrants = """
        WITH namespace_acl AS (
            SELECT n.nspname::text AS object_name, pg_get_userbyid(a.grantee)::text AS role_name,
                   a.privilege_type, a.is_grantable OR a.grantor <> n.nspowner AS bad
            FROM pg_namespace n
            CROSS JOIN LATERAL aclexplode(coalesce(n.nspacl, acldefault('n', n.nspowner))) a
            WHERE n.nspname IN ('c3a2b_private','c3a2b_api','c3a2b_native','c3a2b_crypto') AND a.grantee <> n.nspowner
        ), functions AS (
            SELECT p.*, n.nspname, n.nspname || '.' || p.proname || '(' || oidvectortypes(p.proargtypes) || ')' AS object_name
            FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname IN ('c3a2b_private','c3a2b_api','c3a2b_native','c3a2b_crypto')
        ), function_acl AS (
            SELECT p.object_name, pg_get_userbyid(a.grantee)::text AS role_name,
                   a.privilege_type, a.is_grantable OR a.grantor <> p.proowner AS bad
            FROM functions p
            CROSS JOIN LATERAL aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
            WHERE a.grantee <> p.proowner
        ), actual AS (
            SELECT * FROM namespace_acl UNION ALL SELECT * FROM function_acl
        ), expected(object_name, role_name, privilege_type, bad) AS (
            VALUES
                ('c3a2b_native', 'c3a2b_owner', 'USAGE', false),
                ('c3a2b_crypto', 'c3a2b_owner', 'USAGE', false),
                ('c3a2b_api', 'c3a2b_executor', 'USAGE', false),
                ('c3a2b_api', 'c3a2b_history', 'USAGE', false),
                ('c3a2b_api', 'c3a2b_lifecycle', 'USAGE', false),
                ('c3a2b_api', 'c3a2b_observer', 'USAGE', false),
                ('c3a2b_native.equal_tag(bytea, bytea)', 'c3a2b_owner', 'EXECUTE', false),
                ('c3a2b_crypto.hmac(bytea, bytea, text)', 'c3a2b_owner', 'EXECUTE', false),
                ('c3a2b_crypto.digest(bytea, text)', 'c3a2b_owner', 'EXECUTE', false),
                ('c3a2b_api.open_challenge(smallint, smallint, bytea)', 'c3a2b_executor', 'EXECUTE', false),
                ('c3a2b_api.open_challenge(smallint, smallint, bytea)', 'c3a2b_history', 'EXECUTE', false),
                ('c3a2b_api.verify_and_consume(bytea, bytea)', 'c3a2b_executor', 'EXECUTE', false),
                ('c3a2b_api.verify_and_consume(bytea, bytea)', 'c3a2b_history', 'EXECUTE', false),
                ('c3a2b_api.fence()', 'c3a2b_lifecycle', 'EXECUTE', false),
                ('c3a2b_api.activate(uuid, uuid)', 'c3a2b_lifecycle', 'EXECUTE', false),
                ('c3a2b_api.is_ready()', 'c3a2b_observer', 'EXECUTE', false)
        )
        SELECT NOT EXISTS (
                 (SELECT * FROM actual EXCEPT ALL SELECT * FROM expected)
                 UNION ALL
                 (SELECT * FROM expected EXCEPT ALL SELECT * FROM actual))
           AND (SELECT count(*) FROM functions WHERE nspname = 'c3a2b_api') = 5
           AND NOT EXISTS (SELECT FROM functions WHERE nspname IN ('c3a2b_private', 'c3a2b_api')
               AND (pg_get_userbyid(proowner) <> 'c3a2b_owner'
                    OR prosecdef <> (nspname = 'c3a2b_api')
                    OR (prosecdef AND NOT coalesce(proconfig @> ARRAY['search_path=pg_catalog, pg_temp'], false))))
           AND EXISTS (SELECT FROM pg_roles r WHERE rolname = 'c3a2b_owner'
               AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)
               AND NOT EXISTS (SELECT FROM pg_auth_members WHERE member = r.oid OR roleid = r.oid))
           AND NOT EXISTS (
                SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                CROSS JOIN LATERAL aclexplode(c.relacl) a
                WHERE n.nspname = 'c3a2b_private' AND a.grantee <> c.relowner)
           AND NOT EXISTS (
                SELECT FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                JOIN pg_attribute a ON a.attrelid = c.oid
                WHERE n.nspname = 'c3a2b_private' AND a.attacl IS NOT NULL)
           AND (SELECT count(*) FROM pg_default_acl d JOIN pg_roles r ON r.oid = d.defaclrole
                WHERE d.defaclnamespace = 0 AND d.defaclobjtype = 'f'
                  AND r.rolname IN ('c3a2b_owner', 'c3a2b_bootstrap')
                  AND NOT EXISTS (SELECT FROM aclexplode(d.defaclacl) a
                    WHERE a.grantee = 0 AND a.privilege_type = 'EXECUTE')) = 2
        """;
}
