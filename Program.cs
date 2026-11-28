using DocumentBarcodeScanner.Abstractions;
using DocumentBarcodeScanner.Extensions;
using DocumentBarcodeScanner.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var host = Host.CreateDefaultBuilder(args)
    .ConfigureAppConfiguration((_, config) =>
    {
        config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
    })
    .ConfigureServices((context, services) =>
    {
        services.AddDocumentScanner(context.Configuration);
    })
    .ConfigureLogging((context, logging) =>
    {
        logging.ClearProviders();
        logging.AddSimpleConsole(o =>
        {
            o.SingleLine = true;
            o.TimestampFormat = "HH:mm:ss ";
        });

        var logPath = context.Configuration["Logging:FilePath"];
        if (!string.IsNullOrWhiteSpace(logPath))
            logging.AddFile(logPath);

        logging.SetMinimumLevel(LogLevel.Information);
    })
    .Build();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var pipeline = host.Services.GetRequiredService<IProcessingPipeline>();
await pipeline.RunAsync(cts.Token);