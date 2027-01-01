using JCDataExtractor.Application;

namespace JCDataExtractor.Web;

public sealed class HistoricalImportWorker(HistoricalImportService history) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await history.ProcessNextAsync(stoppingToken);
            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
}
