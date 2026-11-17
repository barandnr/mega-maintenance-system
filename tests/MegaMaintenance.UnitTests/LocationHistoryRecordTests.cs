using System.Reflection;
using MegaMaintenance.Infrastructure.Persistence;

namespace MegaMaintenance.UnitTests;

public sealed class LocationHistoryRecordTests
{
    [Theory]
    [InlineData(typeof(TerminalLocationHistoryHead))]
    [InlineData(typeof(LocationChangeSet))]
    [InlineData(typeof(LocationRevision))]
    public void DbOwnedRecordsExposeNoPublicConstructionOrMutation(Type record)
    {
        Assert.Empty(record.GetConstructors());
        Assert.DoesNotContain(record.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
, method => !method.IsSpecialName);
        Assert.All(record.GetProperties(), property =>
        {
            Assert.True(property.GetMethod!.IsPublic);
            Assert.False(property.SetMethod!.IsPublic);
        });
    }
}
