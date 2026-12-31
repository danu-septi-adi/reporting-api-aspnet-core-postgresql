using System.Text;
using Compastian.Reporting.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connStr = builder.Configuration.GetConnectionString("ReportingDb")
    ?? "Host=localhost;Port=5432;Database=reporting_db;Username=compastian;Password=compastian_dev_pg";

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddCors(opt => opt.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));
builder.Services.AddDbContext<ReportingDbContext>(opt => opt.UseNpgsql(connStr));

var app = builder.Build();
app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Graceful fallback store when PostgreSQL is offline during lightweight local dev
var usePostgres = false;
var memoryReports = ReportingDbContext.GetSeedReports();
var memoryAudits = new List<AuditLogRecord>
{
    new() { Id = 1, Action = "SEED_INITIALIZED", Entity = "reports", Actor = "system", Detail = "Loaded 5 initial compliance & revenue reports.", OccurredAt = DateTimeOffset.UtcNow }
};
var memLock = new object();

try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
    if (await db.Database.CanConnectAsync())
    {
        await db.Database.EnsureCreatedAsync();
        if (!await db.Reports.AnyAsync())
        {
            db.Reports.AddRange(ReportingDbContext.GetSeedReports().Select(r => new ReportRecord
            {
                Code = r.Code, Title = r.Title, ReportType = r.ReportType, Department = r.Department,
                Status = r.Status, AmountIdr = r.AmountIdr, Period = r.Period, CreatedBy = r.CreatedBy, CreatedAt = r.CreatedAt
            }));
            db.AuditLogs.Add(new AuditLogRecord { Action = "SEED_INITIALIZED", Entity = "reports", Actor = "system", Detail = "Seeded PostgreSQL reporting_db." });
            await db.SaveChangesAsync();
        }
        usePostgres = true;
    }
}
catch
{
    usePostgres = false;
}

app.Logger.LogInformation("Compastian Reporting API started (storage={Storage})", usePostgres ? "postgresql" : "memory-fallback");

async Task<List<ReportRecord>> LoadReportsAsync(IServiceProvider sp)
{
    if (usePostgres)
    {
        var db = sp.GetRequiredService<ReportingDbContext>();
        return await db.Reports.AsNoTracking().ToListAsync();
    }
    lock (memLock) return [.. memoryReports];
}

app.MapGet("/health/live", () => Results.Ok(new
{
    status = "ok",
    service = "reporting-service",
    framework = "ASP.NET Core 10"
}));

app.MapGet("/health/ready", async (IServiceProvider sp) =>
{
    var rows = await LoadReportsAsync(sp);
    return Results.Ok(new
    {
        status = "ready",
        service = "reporting-service",
        storage = usePostgres ? "postgresql" : "memory-fallback",
        database = "postgresql (reporting_db)",
        reportCount = rows.Count
    });
});

// High-level LINQ / EF Core filtered & sorted report query
app.MapGet("/api/v1/reports", async (
    IServiceProvider sp,
    string? type,
    string? status,
    string? department,
    string? search,
    string? sort) =>
{
    var items = (await LoadReportsAsync(sp)).AsEnumerable();

    if (!string.IsNullOrWhiteSpace(type))
        items = items.Where(r => r.ReportType.Equals(type, StringComparison.OrdinalIgnoreCase));
    if (!string.IsNullOrWhiteSpace(status))
        items = items.Where(r => r.Status.Equals(status, StringComparison.OrdinalIgnoreCase));
    if (!string.IsNullOrWhiteSpace(department))
        items = items.Where(r => r.Department.Equals(department, StringComparison.OrdinalIgnoreCase));
    if (!string.IsNullOrWhiteSpace(search))
        items = items.Where(r =>
            r.Title.Contains(search, StringComparison.OrdinalIgnoreCase) ||
            r.Code.Contains(search, StringComparison.OrdinalIgnoreCase));

    items = sort switch
    {
        "amount_desc" => items.OrderByDescending(r => r.AmountIdr),
        "amount_asc" => items.OrderBy(r => r.AmountIdr),
        "date_asc" => items.OrderBy(r => r.CreatedAt),
        _ => items.OrderByDescending(r => r.CreatedAt)
    };

    var result = items.ToList();
    return Results.Ok(new
    {
        storage = usePostgres ? "postgresql" : "memory-fallback",
        total = result.Count,
        totalAmountIdr = result.Sum(r => r.AmountIdr),
        data = result
    });
});

// High-level LINQ aggregation summary (GroupBy / Sum / Count)
app.MapGet("/api/v1/reports/summary", async (IServiceProvider sp) =>
{
    var rows = await LoadReportsAsync(sp);
    var byType = rows
        .GroupBy(r => r.ReportType)
        .Select(g => new { type = g.Key, count = g.Count(), totalAmountIdr = g.Sum(x => x.AmountIdr) })
        .OrderByDescending(x => x.totalAmountIdr)
        .ToList();
    var byStatus = rows
        .GroupBy(r => r.Status)
        .Select(g => new { status = g.Key, count = g.Count() })
        .ToList();

    return Results.Ok(new
    {
        service = "reporting-service",
        storage = usePostgres ? "postgresql" : "memory-fallback",
        generatedAt = DateTimeOffset.UtcNow,
        supportedFormats = new[] { "json", "csv" },
        totalReports = rows.Count,
        totalAmountIdr = rows.Sum(r => r.AmountIdr),
        byType,
        byStatus
    });
});

// Stream RFC-4180 CSV export
app.MapGet("/api/v1/reports/export/csv", async (IServiceProvider sp) =>
{
    static string Esc(string v) => "\"" + v.Replace("\"", "\"\"") + "\"";
    var rows = await LoadReportsAsync(sp);
    var sb = new StringBuilder();
    sb.AppendLine("Code,Title,Type,Department,Status,AmountIDR,Period,CreatedBy,CreatedAt");
    foreach (var r in rows.OrderByDescending(x => x.CreatedAt))
    {
        sb.AppendLine(string.Join(",",
            Esc(r.Code), Esc(r.Title), Esc(r.ReportType), Esc(r.Department),
            Esc(r.Status), r.AmountIdr.ToString("0.00"), Esc(r.Period),
            Esc(r.CreatedBy), Esc(r.CreatedAt.ToString("O"))));
    }
    return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", "compastian-reports.csv");
});

app.MapPost("/api/v1/reports", async (IServiceProvider sp, CreateReportRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.Title))
        return Results.BadRequest(new { error = "Title is required." });

    var code = string.IsNullOrWhiteSpace(req.Code)
        ? $"RPT-{DateTimeOffset.UtcNow:yyyyMMdd}-{Random.Shared.Next(100, 999)}"
        : req.Code.Trim();

    var record = new ReportRecord
    {
        Code = code,
        Title = req.Title.Trim(),
        ReportType = string.IsNullOrWhiteSpace(req.ReportType) ? "revenue" : req.ReportType.Trim().ToLowerInvariant(),
        Department = string.IsNullOrWhiteSpace(req.Department) ? "Commerce" : req.Department.Trim(),
        Status = "draft",
        AmountIdr = Math.Max(0, req.AmountIdr),
        Period = string.IsNullOrWhiteSpace(req.Period) ? DateTimeOffset.UtcNow.ToString("yyyy-MM") : req.Period.Trim(),
        CreatedBy = string.IsNullOrWhiteSpace(req.CreatedBy) ? "api-client" : req.CreatedBy.Trim(),
        CreatedAt = DateTimeOffset.UtcNow
    };

    var audit = new AuditLogRecord
    {
        Action = "REPORT_CREATED",
        Entity = code,
        Actor = record.CreatedBy,
        Detail = $"Created report '{record.Title}' ({record.AmountIdr:N0} IDR)",
        OccurredAt = DateTimeOffset.UtcNow
    };

    if (usePostgres)
    {
        var db = sp.GetRequiredService<ReportingDbContext>();
        db.Reports.Add(record);
        db.AuditLogs.Add(audit);
        await db.SaveChangesAsync();
    }
    else
    {
        lock (memLock)
        {
            record.Id = memoryReports.Count + 1;
            audit.Id = memoryAudits.Count + 1;
            memoryReports.Add(record);
            memoryAudits.Add(audit);
        }
    }

    return Results.Created($"/api/v1/reports/{record.Id}", record);
});

app.MapGet("/api/v1/audit-logs", async (IServiceProvider sp) =>
{
    if (usePostgres)
    {
        var db = sp.GetRequiredService<ReportingDbContext>();
        var logs = await db.AuditLogs.AsNoTracking().OrderByDescending(x => x.OccurredAt).Take(100).ToListAsync();
        return Results.Ok(new { storage = "postgresql", count = logs.Count, data = logs });
    }
    lock (memLock)
    {
        var logs = memoryAudits.OrderByDescending(x => x.OccurredAt).Take(100).ToList();
        return Results.Ok(new { storage = "memory-fallback", count = logs.Count, data = logs });
    }
});

app.Run("http://0.0.0.0:" + (Environment.GetEnvironmentVariable("PORT") ?? "8701"));

public sealed record CreateReportRequest(
    string? Code,
    string Title,
    string? ReportType,
    string? Department,
    decimal AmountIdr,
    string? Period,
    string? CreatedBy
);
