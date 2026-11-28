using System.Data;
using DocumentBarcodeScanner.Abstractions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DocumentBarcodeScanner.Services;

public sealed class SqlBarcodeValidator : IBarcodeValidator
{
    private readonly string _connectionString;
    private readonly string _procedureName;
    private readonly ILogger<SqlBarcodeValidator> _logger;

    public SqlBarcodeValidator(IConfiguration config, ILogger<SqlBarcodeValidator> logger)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing connection string 'DefaultConnection'.");
        _procedureName = config["StoredProcedures:ValidateBarcode"]
            ?? throw new InvalidOperationException("Missing 'StoredProcedures:ValidateBarcode'.");
        _logger = logger;
    }

    public async Task<bool> IsKnownAsync(string barcode, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand(_procedureName, connection)
            {
                CommandType = CommandType.StoredProcedure
            };
            command.Parameters.AddWithValue("@Barcode", barcode);

            var result = await command.ExecuteScalarAsync(cancellationToken);
            return result is not null && Convert.ToInt32(result) > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "DB validation failed for barcode {Barcode}", barcode);
            return false; // fail-safe: unknown if DB unreachable
        }
    }
}