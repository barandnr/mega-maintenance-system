using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace MegaMaintenance.Infrastructure.Health;

public sealed class PostgresReadinessCheck(string? connectionString) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return HealthCheckResult.Unhealthy("Database configuration is missing.");
        }

        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString)
            {
                Timeout = 3,
                CommandTimeout = 3,
                IncludeErrorDetail = false,
                LogParameters = false
            };

            if (string.IsNullOrWhiteSpace(settings.Host)
                || string.IsNullOrWhiteSpace(settings.Database)
                || string.IsNullOrWhiteSpace(settings.Username))
            {
                return HealthCheckResult.Unhealthy("Database configuration is incomplete.");
            }

            await using var connection = new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (ArgumentException)
        {
            return HealthCheckResult.Unhealthy("Database configuration is invalid.");
        }
        catch (NpgsqlException)
        {
            return HealthCheckResult.Unhealthy("Database is unavailable.");
        }
        catch (TimeoutException)
        {
            return HealthCheckResult.Unhealthy("Database check timed out.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return HealthCheckResult.Unhealthy("Database check timed out.");
        }
    }
}
