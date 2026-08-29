using Dapper;
using DiagnosisRegistry.Api.Application;
using Microsoft.Data.Sqlite;

namespace DiagnosisRegistry.Api.Infrastructure;

/// <summary>
/// Zestawienie liczby rozpoznań w podziale na kod ICD-10 — surowy SQL wykonany
/// Dapperem wprost na SQLite, poza EF i poza pamięcią procesu.
/// </summary>
public sealed class DiagnosisStatsRepository
{
    private readonly string _connectionString;

    public DiagnosisStatsRepository(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Registry")
            ?? throw new InvalidOperationException("Brak connection stringa 'Registry'.");
    }

    public async Task<PagedResponse<DiagnosisCountRow>> CountByCodeAsync(
        int page, int pageSize, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(ct);

        const string countSql = """
            SELECT COUNT(*)
            FROM (SELECT 1 FROM Diagnoses GROUP BY IcdCode);
            """;
        var total = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, cancellationToken: ct));

        const string sql = """
            SELECT
                d.IcdCode  AS IcdCode,
                MIN(d.CodeDisplay) AS Display,
                COUNT(*)   AS Count
            FROM Diagnoses AS d
            GROUP BY d.IcdCode
            ORDER BY COUNT(*) DESC, d.IcdCode ASC
            LIMIT @Take OFFSET @Skip;
            """;
        var rows = await connection.QueryAsync<DiagnosisCountRow>(
            new CommandDefinition(
                sql,
                new { Take = pageSize, Skip = (page - 1) * pageSize },
                cancellationToken: ct));

        return new PagedResponse<DiagnosisCountRow>(rows.ToList(), page, pageSize, total);
    }
}
