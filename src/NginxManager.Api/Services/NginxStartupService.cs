namespace NginxManager.Api.Services;

public sealed class NginxStartupService(
    IServiceScopeFactory scopeFactory,
    ILogger<NginxStartupService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var nginx = scope.ServiceProvider.GetRequiredService<NginxEnvironmentService>();
            var status = await nginx.GetStatusAsync(cancellationToken);
            if (status.State == "running")
            {
                logger.LogInformation("Managed Nginx is already running with PID {ProcessId}.", status.ProcessId);
                return;
            }
            if (status.State == "unconfigured" || !status.ConfigReady)
            {
                logger.LogInformation("Managed Nginx auto-start skipped: {Message}", status.Message ?? "configuration is not ready");
                return;
            }

            var result = await nginx.ExecuteActionAsync("start", cancellationToken);
            if (result.Success)
                logger.LogInformation("Managed Nginx started automatically. {Output}", result.Output);
            else
                logger.LogWarning("Managed Nginx auto-start failed: {Error}", result.Error);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Managed Nginx auto-start failed unexpectedly.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
