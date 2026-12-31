using JCDataExtractor.Application;
using Microsoft.Extensions.Options;

namespace JCDataExtractor.Web
{
    /// <summary>
    /// Phase 4 automation: daily next-meeting import and post-race results
    /// refresh. Disabled unless ScheduledImport:Enabled is true. Uses the
    /// same import pipeline, per-batch stopper and store as manual imports;
    /// a failed run is logged and recorded, never crashes the host.
    /// </summary>
    public class ScheduledImportService : BackgroundService
    {
        private readonly MeetingImportService _importService;
        private readonly ISnapshotStore _store;
        private readonly ScheduledImportOptions _options;
        private readonly ScheduledImportStatus _status;
        private readonly ILogger<ScheduledImportService> _logger;

        public ScheduledImportService(
            MeetingImportService importService,
            ISnapshotStore store,
            IOptions<ScheduledImportOptions> options,
            ScheduledImportStatus status,
            ILogger<ScheduledImportService> logger)
        {
            _importService = importService;
            _store = store;
            _options = options.Value;
            _status = status;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Enabled)
            {
                _logger.LogInformation(
                    "Scheduled imports disabled (ScheduledImport:Enabled=false).");
                return;
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                var next = ScheduleCalculator.NextRun(DateTimeOffset.Now, _options);
                _status.NextRun = next;
                _logger.LogInformation(
                    "Next scheduled import: {Kind} at {At}.", next.Kind, next.At);

                var wait = next.At - DateTimeOffset.Now;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, stoppingToken);
                }

                await RunOnceAsync(next.Kind, stoppingToken);
            }
        }

        internal async Task RunOnceAsync(string kind, CancellationToken cancellationToken)
        {
            _status.LastRunAt = DateTimeOffset.Now;
            _status.LastRunKind = kind;
            try
            {
                var importOptions = _options.ToImportOptions();
                (DateTime Date, string Course)? meeting;
                if (kind == "results-refresh")
                {
                    // Refresh today's meeting if one is published; otherwise
                    // there is nothing to refresh and the run is a no-op.
                    meeting = await _importService.FindNextRaceMeetingAsync(
                        DateTime.Today, "HV", importOptions, cancellationToken);
                    if (meeting == null || meeting.Value.Date != DateTime.Today)
                    {
                        _status.LastResult = "No meeting today; nothing to refresh.";
                        _logger.LogInformation("{Result}", _status.LastResult);
                        return;
                    }
                }
                else
                {
                    meeting = await _importService.FindNextRaceMeetingAsync(
                        DateTime.Today, "HV", importOptions, cancellationToken);
                    if (meeting == null)
                    {
                        _status.LastResult = "No published meeting found in next 14 days.";
                        _logger.LogWarning("{Result}", _status.LastResult);
                        return;
                    }
                }

                var snapshot = await _importService.ImportAsync(
                    meeting.Value.Date, meeting.Value.Course,
                    cancellationToken: cancellationToken, options: importOptions);
                var id = await _store.SaveAsync(snapshot, cancellationToken);
                _status.LastResult =
                    $"{snapshot.Status} snapshot {id} " +
                    $"({snapshot.Cards.Count} races, {snapshot.MissingData.Count} missing).";
                _logger.LogInformation(
                    "Scheduled {Kind} import: {Result}", kind, _status.LastResult);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _status.LastResult = $"Failed: {exception.Message}";
                _logger.LogError(exception, "Scheduled {Kind} import failed.", kind);
            }
        }
    }
}
