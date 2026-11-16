namespace MegaMaintenance.Infrastructure.Persistence;

internal static class MaintenanceConstraints
{
    internal const string NonEmptyId = "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid";

    // Explicit .NET 10 Unicode whitespace set. PostgreSQL's default btrim removes only U+0020;
    // a locale-dependent regex would not reliably match string.IsNullOrWhiteSpace.
    internal const string NonBlankDisplayName =
        """length(btrim("DisplayName", U&'\0009\000A\000B\000C\000D\0020\0085\00A0\1680\2000\2001\2002\2003\2004\2005\2006\2007\2008\2009\200A\2028\2029\202F\205F\3000')) > 0""";
}
