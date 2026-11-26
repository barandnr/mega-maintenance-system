namespace MegaMaintenance.Application.Authorization.Proof;

internal static class ProofWireTime
{
    internal static DateTimeOffset FromMicroseconds(long value)
    {
        try
        {
            return DateTimeOffset.UnixEpoch.AddTicks(checked(value * TimeSpan.TicksPerMicrosecond));
        }
        catch (Exception exception) when (exception is OverflowException or ArgumentOutOfRangeException)
        {
            throw new FormatException("The wire timestamp is out of range.");
        }
    }

    internal static long ToMicroseconds(DateTimeOffset value)
    {
        var ticks = value.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        if (ticks % TimeSpan.TicksPerMicrosecond != 0)
            throw new FormatException("The wire timestamp requires whole microseconds.");

        return ticks / TimeSpan.TicksPerMicrosecond;
    }
}
