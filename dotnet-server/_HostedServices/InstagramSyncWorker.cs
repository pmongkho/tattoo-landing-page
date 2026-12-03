using dotnet_server._Integrations;
using dotnet_server._Services;
using Microsoft.Extensions.Options;

namespace dotnet_server._HostedServices;

public class InstagramSyncWorker(IServiceScopeFactory scopes, IOptions<InstagramOptions> options,
    ILogger<InstagramSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!string.IsNullOrWhiteSpace(options.Value.AccessToken))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<InstagramSyncService>().SyncAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (InstagramGraphException ex) when (ex.TokenRejected && options.Value.UsesFacebookLogin())
                {
                    logger.LogError(
                        "The Facebook Page access token was rejected by graph.facebook.com (HTTP {Status}, Graph error {Code}) for Instagram user {UserId}. The token was not refreshed. Saved posts were kept; the homepage shows those posts, or the built-in photos when none are cached. Set a new Page token in Instagram__AccessToken.",
                        (int?)ex.StatusCode, ex.GraphCode, options.Value.UserId);
                }
                catch (InstagramGraphException ex)
                {
                    logger.LogWarning(
                        "Instagram sync failed (HTTP {Status}, Graph error {Code}). The saved gallery was kept.",
                        (int?)ex.StatusCode, ex.GraphCode);
                }
                catch (InvalidOperationException ex)
                {
                    logger.LogWarning("Instagram sync did not run: {Reason}", ex.Message);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Instagram sync failed. The saved gallery was kept. Check the token, permissions, API version, database migrations, and network access.");
                }
            }
            await Task.Delay(TimeSpan.FromMinutes(Math.Clamp(options.Value.SyncMinutes, 5, 1440)), stoppingToken);
        }
    }
}
