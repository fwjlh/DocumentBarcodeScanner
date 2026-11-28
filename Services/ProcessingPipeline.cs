using DocumentBarcodeScanner.Abstractions;
using DocumentBarcodeScanner.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace DocumentBarcodeScanner.Services;

public sealed class ProcessingPipeline : IProcessingPipeline
{
    private readonly DocumentProcessor _processor;
    private readonly IFileSystemService _fs;
    private readonly ILogger<ProcessingPipeline> _logger;
    private readonly ScannerOptions _options;
    private readonly ResiliencePipeline _retryPipeline;

    public ProcessingPipeline(
        IDocumentProcessor processor,
        IFileSystemService fs,
        IOptions<ScannerOptions> options,
        ILogger<ProcessingPipeline> logger)
    {
        _processor = (DocumentProcessor)processor;
        _fs = fs;
        _options = options.Value;
        _logger = logger;

        _retryPipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder()
                    .Handle<IOException>()
                    .Handle<UnauthorizedAccessException>(),
                MaxRetryAttempts = _options.MaxRetries,
                Delay = TimeSpan.FromSeconds(2),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                OnRetry = args =>
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                        _logger.LogWarning("Retry #{Attempt} — {Reason}",
                            args.AttemptNumber, args.Outcome.Exception?.Message);
                    return default;
                }
            })
            .Build();
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        _fs.EnsureDirectory(_options.TargetFolder);
        _fs.EnsureDirectory(_options.ProcessedFolder);
        _fs.EnsureDirectory(_options.FailedFolder);

        _logger.LogInformation("Watching {Folder} (recurse={Recurse})",
            _options.TargetFolder, _options.RecurseSubfolders);

        while (!cancellationToken.IsCancellationRequested)
        {
            var files = _fs.EnumerateFiles(_options.TargetFolder, _options.RecurseSubfolders).ToList();
            if (files.Count == 0)
            {
                if (_options.OneShotMode)
                {
                    _logger.LogInformation("One-shot mode: Input is empty, exiting.");
                    break;
                }

                try { await Task.Delay(TimeSpan.FromSeconds(_options.PollIntervalSeconds), cancellationToken); }
                catch (OperationCanceledException) { break; }
                continue;
            }

            var report = new ScanReport();
            _processor.Report = _options.UseFilenameAsGroundTruth ? report : null;

            _logger.LogInformation("Starting pass over {Count} file(s)", files.Count);

            foreach (var file in files)
            {
                if (cancellationToken.IsCancellationRequested) break;

                if (!_processor.CanProcess(file))
                {
                    if (_logger.IsEnabled(LogLevel.Debug))
                        _logger.LogDebug("Skipping unsupported file {File}", file);
                    continue;
                }

                try
                {
                    await _retryPipeline.ExecuteAsync(
                        async token => await _processor.ProcessAsync(file, token),
                        cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unrecoverable failure processing {File}", file);
                }
            }

            // Always write the report — even during shutdown. The cancellation
            // token would otherwise abandon a half-written CSV.
            if (_options.UseFilenameAsGroundTruth)
            {
                var summary = report.ToSummary();
                _logger.LogInformation("{Summary}", summary);

                var reportPath = _fs.Combine(_options.ProcessedFolder,
                    $"report-{DateTime.Now:yyyy-MM-dd-HHmmss}.csv");

                try
                {
                    await report.WriteCsvAsync(reportPath, CancellationToken.None);
                    _logger.LogInformation("Report written to {Path}", reportPath);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to write report to {Path}", reportPath);
                }
            }

            _processor.Report = null;

            if (_options.OneShotMode)
            {
                _logger.LogInformation("One-shot mode complete. Exiting.");
                break;
            }

            if (cancellationToken.IsCancellationRequested) break;

            try { await Task.Delay(TimeSpan.FromSeconds(_options.PollIntervalSeconds), cancellationToken); }
            catch (OperationCanceledException) { break; }
        }

        _logger.LogInformation("Pipeline stopped.");
    }
}