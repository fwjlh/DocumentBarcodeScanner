using DocumentBarcodeScanner.Abstractions;
using DocumentBarcodeScanner.Models;
using DocumentBarcodeScanner.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DocumentBarcodeScanner.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDocumentScanner(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ScannerOptions>(
            configuration.GetSection(ScannerOptions.SectionName));
        services.Configure<AiBarcodeOptions>(
            configuration.GetSection(AiBarcodeOptions.SectionName));

        // Core pipeline
        services.AddSingleton<IPdfSplitter, DocnetPdfSplitter>();
        services.AddSingleton<ITiffSplitter, LibTiffSplitter>();
        services.AddSingleton<IImageLoader, OpenCvImageLoader>();
        services.AddSingleton<IFileSystemService, PhysicalFileSystemService>();
        services.AddSingleton<IDocumentProcessor, DocumentProcessor>();
        services.AddSingleton<IProcessingPipeline, ProcessingPipeline>();

        // AI region detector — the current AI plug point
        services.AddSingleton<IBarcodeRegionDetector>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<AiBarcodeOptions>>().Value;
            return new AiBarcodeRegionDetector(
                opts.ModelPath, opts.InputWidth, opts.InputHeight,
                opts.ConfidenceThreshold,
                sp.GetRequiredService<ILogger<AiBarcodeRegionDetector>>());
        });

        // OCR fallback
        services.AddSingleton<OcrBarcodeFallback>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<AiBarcodeOptions>>().Value;
            return new OcrBarcodeFallback(
                opts.OcrModelFolder,
                sp.GetRequiredService<IBarcodeRegionDetector>(),
                sp.GetRequiredService<ILogger<OcrBarcodeFallback>>());
        });

        // Direct decoders
        services.AddSingleton<ZXingCppBarcodeExtractor>();
        services.AddSingleton<BarcodeExtractor>();

        // Composite orchestrator
        services.AddSingleton<IBarcodeExtractor, CompositeBarcodeExtractor>();

        // Validator
        services.AddSingleton<IBarcodeValidator>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ScannerOptions>>().Value;
            return options.SkipDatabaseValidation
                ? new AlwaysKnownBarcodeValidator()
                : ActivatorUtilities.CreateInstance<SqlBarcodeValidator>(sp);
        });

        return services;
    }
}