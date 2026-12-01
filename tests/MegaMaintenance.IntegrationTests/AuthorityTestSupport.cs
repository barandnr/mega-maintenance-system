using System.Reflection;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class AuthorityTestStore(RecordAuditTestStore records) : IAsyncDisposable
{
    internal const string Migration = "20261119105238_AddAuthorityFoundation";
    internal RecordAuditTestStore Records { get; } = records;
    internal string ConnectionString => Records.ConnectionString;
    internal Guid OrganizationId => Records.OrganizationId;
    internal Guid TerminalId => Records.Installations.TerminalId;

    internal static async Task<AuthorityTestStore> CreateAsync(string validatedConnection, bool migrate = true,
        bool identityFirst = false, bool seedRecords = true)
    {
        var store = new AuthorityTestStore(await RecordAuditTestStore.CreateAsync(validatedConnection, identityFirst: identityFirst,
            seedRecords: seedRecords));
        if (migrate)
        {
            await store.PrepareExtensionAsync();
            await store.MigrateAsync();
        }
        return store;
    }

    internal async Task PrepareExtensionAsync()
    {
        var repository = typeof(AuthorityTestStore).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        var sql = await File.ReadAllTextAsync(Path.Combine(repository, "ops", "postgresql", "prepare-authority-foundation.sql"));
        await using var admin = await OpenAdminAsync();
        await HistoryTestSupport.ExecuteAsync(admin, sql);
    }

    internal async Task MigrateAsync()
    {
        await using var scope = Records.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().GetService<IMigrator>().MigrateAsync(Migration);
    }

    internal Task<NpgsqlConnection> OpenAsync() => Records.OpenAsync();

    internal async Task<NpgsqlConnection> OpenAdminAsync()
    {
        var settings = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString)
        {
            Database = new NpgsqlConnectionStringBuilder(ConnectionString).Database,
            Pooling = false
        };
        var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    internal async Task BeginWriterAsync(NpgsqlConnection connection)
    {
        await Records.BeginActorAsync(connection);
        await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_record_audit_writer");
    }

    internal async Task<Guid> CreateAccountAsync(AccountKind kind = AccountKind.Customer)
    {
        await using var scope = Records.Factory.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAccountStorage>().CreateAsync(
            "synthetic-c1-" + Guid.NewGuid().ToString("N"), SessionTestAccounts.Password, kind);
        Assert.Equal(AccountStorageError.None, result.Error);
        var id = result.Account!.Id;
        await using var connection = await OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE public.\"AspNetUsers\" SET \"IsActive\"=true WHERE \"Id\"='{id}'");
        return id;
    }

    internal async Task<Guid> AssociationAsync(NpgsqlConnection connection, Guid? organization = null, Guid? terminal = null)
    {
        var id = Guid.NewGuid();
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            INSERT INTO maintenance."OrganizationTerminalAssociations"("Id","OrganizationId","TerminalId")
            VALUES('{id}','{organization ?? OrganizationId}','{terminal ?? TerminalId}')
            """);
        return id;
    }

    internal static Task MembershipAsync(NpgsqlConnection connection, Guid account, Guid organization) =>
        HistoryTestSupport.ExecuteAsync(connection, $"""
            INSERT INTO maintenance."AccountOrganizationMemberships"("AccountId","OrganizationId") VALUES('{account}','{organization}')
            """);

    internal static async Task RejectAsync(NpgsqlConnection connection, string sql, params string[] states)
    {
        await HistoryTestSupport.ExecuteAsync(connection, "SAVEPOINT c1_rejection");
        var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(connection, sql));
        Assert.Contains(error.SqlState, states);
        await HistoryTestSupport.ExecuteAsync(connection, "ROLLBACK TO SAVEPOINT c1_rejection; RELEASE SAVEPOINT c1_rejection");
    }

    public ValueTask DisposeAsync() => Records.DisposeAsync();
}
