using Microsoft.Extensions.Options;
using Roadwatch.Data;

namespace Roadwatch.Api;

/// <summary>Configuration section <c>Routes</c>.</summary>
public sealed class SavedRouteOptions
{
    /// <summary>A saved route nobody has opened for this many days is deleted. The demo route never is.</summary>
    public int ExpireAfterDays { get; set; } = 365;
}

/// <summary>
/// Once at startup and then daily, deletes saved routes nobody has opened for <see cref="SavedRouteOptions.ExpireAfterDays"/>.
/// A route is someone's home and work, so a forgotten one shouldn't stay on the server for good (ADR 0008).
/// One instance on one VPS, so there's nothing to coordinate.
/// </summary>
internal sealed partial class RouteExpiry(IServiceScopeFactory scopes, IOptions<SavedRouteOptions> options, ILogger<RouteExpiry> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var unusedFor = TimeSpan.FromDays(options.Value.ExpireAfterDays);
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<RouteStore>().DeleteUnusedAsync(unusedFor, stoppingToken);
                if (deleted > 0) Expired(log, deleted, options.Value.ExpireAfterDays);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Try again tomorrow rather than stopping the API.
                Failed(log, e);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} routes not opened for {Days} days")]
    private static partial void Expired(ILogger log, int count, int days);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't delete expired routes")]
    private static partial void Failed(ILogger log, Exception e);
}
