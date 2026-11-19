namespace MegaMaintenance.Application.Records;

// Internal server context. Never bind this from an HTTP request DTO or a role claim.
public sealed record RecordActorSession(Guid AccountId, Guid SessionId);

public interface IRecordActorContext
{
    RecordActorSession? Current { get; }
}
