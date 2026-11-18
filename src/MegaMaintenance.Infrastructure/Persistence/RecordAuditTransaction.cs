using System.Data;
using MegaMaintenance.Application.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace MegaMaintenance.Infrastructure.Persistence;

// Internal persistence foundation, not an authorization entry point. No business endpoint calls it in B2.7.
public sealed class RecordAuditTransaction(MaintenanceContext context, IRecordActorContext actorContext)
{
    public async Task ExecuteAsync(Func<CancellationToken, Task> mutation, IsolationLevel isolation = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        var actor = actorContext.Current;
        if (actor is null || actor.AccountId == Guid.Empty || actor.SessionId == Guid.Empty)
            throw new InvalidOperationException("A validated server session is required.");
        if (isolation is not (IsolationLevel.ReadCommitted or IsolationLevel.Serializable))
            throw new ArgumentOutOfRangeException(nameof(isolation));
        await using var transaction = await context.Database.BeginTransactionAsync(isolation, cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand("SELECT maintenance.record_audit_begin_actor(@account,@session)",
                (NpgsqlConnection)context.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction());
            command.Parameters.AddWithValue("account", actor.AccountId);
            command.Parameters.AddWithValue("session", actor.SessionId);
            await command.ExecuteNonQueryAsync(cancellationToken);
            await mutation(cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            command.CommandText = "SELECT maintenance.record_audit_assert_actor()";
            command.Parameters.Clear();
            await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            context.ChangeTracker.Clear();
            // await using rolls back unfinished work. A rejected COMMIT may already have completed the transaction.
            throw; // 40001/40P01 retries must repeat the complete decision and mutation in a new transaction.
        }
    }
}

internal sealed class UnavailableRecordActorContext : IRecordActorContext
{
    public RecordActorSession? Current => null;
}
