using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Persistence;

namespace MegaMaintenance.UnitTests;

public sealed class RecordEvidenceTests
{
    [Theory]
    [InlineData(RecordTargetKind.Organization)]
    [InlineData(RecordTargetKind.Terminal)]
    [InlineData(RecordTargetKind.Location)]
    [InlineData(RecordTargetKind.LocationRevision)]
    [InlineData(RecordTargetKind.FunctionalPosition)]
    [InlineData(RecordTargetKind.PositionRevision)]
    [InlineData(RecordTargetKind.PhysicalAsset)]
    [InlineData(RecordTargetKind.AssetInstallation)]
    public void TypedTargetsRequireExactlyTheirOwnCompositeComponents(RecordTargetKind kind)
    {
        var scoped = kind is RecordTargetKind.Location or RecordTargetKind.LocationRevision
            or RecordTargetKind.FunctionalPosition or RecordTargetKind.PositionRevision;
        var revision = kind is RecordTargetKind.LocationRevision or RecordTargetKind.PositionRevision;
        var target = new RecordTarget(kind, Guid.NewGuid(), scoped ? Guid.NewGuid() : null, revision ? 1 : null);
        Assert.True(target.IsValid);
        Assert.False((target with { Id = Guid.Empty }).IsValid);
        Assert.False((target with { Kind = RecordTargetKind.None }).IsValid);
        Assert.False((target with { Kind = (RecordTargetKind)99 }).IsValid);
        if (scoped)
        {
            Assert.False((target with { TerminalId = Guid.Empty }).IsValid);
            Assert.False((target with { TerminalId = null }).IsValid);
        }
        else Assert.False((target with { TerminalId = Guid.NewGuid() }).IsValid);
        if (revision)
        {
            Assert.False((target with { RevisionNumber = 0 }).IsValid);
            Assert.False((target with { RevisionNumber = null }).IsValid);
        }
        else Assert.False((target with { RevisionNumber = 1 }).IsValid);
    }

    [Fact]
    public void EvidenceHasNoPublicConstructionMutationOrPayloadAndFutureEventFamiliesRemainVocabulary()
    {
        Assert.Empty(typeof(RecordResponsibility).GetConstructors());
        Assert.Empty(typeof(AuditEvent).GetConstructors());
        Assert.All(typeof(RecordResponsibility).GetProperties(), property => Assert.False(property.SetMethod?.IsPublic));
        Assert.All(typeof(AuditEvent).GetProperties(), property => Assert.False(property.SetMethod?.IsPublic));
        Assert.All(typeof(AuditEvent).GetProperties(), property => Assert.NotEqual(typeof(string), property.PropertyType));
        Assert.Equal(14, Enum.GetValues<AuditEventKind>().Length);
        Assert.Equal(14, Enum.GetValues<AuditEventKind>().Distinct().Count());
        Assert.Contains(AuditEventKind.PermissionGrant, Enum.GetValues<AuditEventKind>());
        Assert.Contains(AuditEventKind.PermissionRevoke, Enum.GetValues<AuditEventKind>());
        Assert.Contains(AuditEventKind.TerminalAssignment, Enum.GetValues<AuditEventKind>());
        Assert.Contains(AuditEventKind.RoleChange, Enum.GetValues<AuditEventKind>());
        Assert.Contains(AuditEventKind.AssociationChange, Enum.GetValues<AuditEventKind>());
        Assert.Contains(AuditEventKind.SensitiveRead, Enum.GetValues<AuditEventKind>());
        Assert.Contains(AuditEventKind.InventoryRead, Enum.GetValues<AuditEventKind>());
        Assert.Contains(AuditEventKind.IdorAttempt, Enum.GetValues<AuditEventKind>());
    }
}
