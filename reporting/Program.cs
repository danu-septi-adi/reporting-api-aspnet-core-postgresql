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
app.UseStaticFiles();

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

app.MapGet("/", () => Results.Content("""
<!doctype html>
<html lang="id">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Compastian Reporting API — Console (ASP.NET Core 10)</title>
  <meta name="description" content="Reporting, Revenue Summary, Audit Logs &amp; CSV Export Console untuk Compastian Group (.NET 10 + PostgreSQL)." />
  <meta name="geo.region" content="ID-JI" /><meta name="geo.placename" content="Surabaya" /><meta name="theme-color" content="#07090D" />
  <link rel="icon" href="/brand/favicon.ico" sizes="any" />
  <link rel="icon" type="image/png" sizes="512x512" href="/brand/favicon-512.png" />
  <link rel="apple-touch-icon" sizes="180x180" href="/brand/apple-touch-icon.png" />
  <meta property="og:title" content="Compastian Reporting API Console (.NET 10)" />
  <meta property="og:image" content="/brand/og-image.jpg" />
  <style>
    :root{--ink:#f3f4f6;--muted:#9ca3af;--pri:#ff6a1a;--sec:#ffb020;--ok:#10b981}
    *{box-sizing:border-box}
    body{margin:0;min-height:100vh;font-family:'Segoe UI',system-ui,sans-serif;background:#07090d;background-image:radial-gradient(900px 550px at 88% -8%,rgba(255,106,26,.15),transparent 62%);color:var(--ink)}
    .shell{max-width:1180px;margin:0 auto;padding:18px 16px 48px}
    .glass{background:linear-gradient(155deg,rgba(255,255,255,.065),rgba(255,255,255,.018));backdrop-filter:blur(20px);border:1px solid rgba(255,255,255,.12);border-radius:20px}
    .status{display:flex;gap:8px;justify-content:flex-end;flex-wrap:wrap;margin-bottom:10px}
    .pill{display:inline-flex;align-items:center;gap:6px;padding:4px 10px;border-radius:999px;font-size:11px;font-family:ui-monospace,Consolas,monospace;background:rgba(255,255,255,.05);border:1px solid rgba(255,255,255,.14);color:#cbd5e1}
    .dot{width:7px;height:7px;border-radius:50%;background:var(--ok)}
    header{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:12px 20px;border-radius:999px;margin-bottom:24px;flex-wrap:wrap}
    .brand{display:flex;align-items:center;gap:10px;text-decoration:none;color:#fff;font-weight:800;font-size:14.5px;letter-spacing:.05em}
    .brand img{height:32px;width:auto}
    nav{display:flex;gap:12px;flex-wrap:nowrap;align-items:center}
    nav a{color:#cbd5e1;text-decoration:none;font-size:13px;font-weight:500;white-space:nowrap} nav a:hover{color:var(--pri)}
    .burger{display:none;align-items:center;justify-content:center;width:38px;height:38px;border-radius:999px;background:rgba(255,255,255,.06);border:1px solid rgba(255,255,255,.16);color:#fff;cursor:pointer;font-size:17px;flex-shrink:0}
    header.open nav{display:flex;flex-direction:column;align-items:stretch;width:100%;padding-top:12px;margin-top:8px;border-top:1px solid rgba(255,255,255,.1)}
    .btn{background:linear-gradient(180deg,#ff7a2f,#e8590c);color:#fff;border-radius:999px;padding:7px 14px;font-size:12.5px;font-weight:600;text-decoration:none;text-align:center}
    .kpis{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:14px;margin:20px 0}
    .card{padding:20px} .val{font-size:26px;font-weight:800;margin-top:6px}
    .mono{font-family:ui-monospace,Consolas,monospace} .muted{color:var(--muted);font-size:13px}
    .wrap{overflow:auto;max-height:360px;border:1px solid rgba(255,255,255,.08);border-radius:12px;background:rgba(7,9,13,.45)}
    table{width:100%;border-collapse:collapse;font-size:12.5px}
    th,td{text-align:left;padding:10px 12px;border-bottom:1px solid rgba(255,255,255,.07)}
    th{position:sticky;top:0;background:#0d111a;color:var(--sec);font-family:ui-monospace,Consolas,monospace;font-size:10.5px;text-transform:uppercase}
    @media(max-width:920px){nav{display:none}.burger{display:inline-flex}}
    @media(max-width:720px){.kpis{grid-template-columns:1fr} header{border-radius:18px}}
  </style>
</head>
<body>
  <div class="shell">
    <div class="status"><span class="pill"><span class="dot"></span>.NET 10 Reporting Ready</span><span class="pill" id="s-store">storage: ...</span></div>
    <header class="glass">
      <a class="brand" href="/"><img src="/brand/logo-cg-dark-bg.png" alt="Compastian Group" />COMPASTIAN <span style="font-weight:400;color:#9ca3af">REPORTING</span></a>
      <button type="button" class="burger" aria-label="Buka menu" aria-expanded="false" onclick="const h=this.closest('header');const o=h.classList.toggle('open');this.setAttribute('aria-expanded',o);this.textContent=o?'✕':'☰';">☰</button>
      <nav>
        <a href="http://localhost:3000/" target="_blank">Marketfront ↗</a>
        <a href="http://localhost:5173/" target="_blank">Command ↗</a>
        <a href="http://127.0.0.1:8404/" target="_blank">AI Console ↗</a>
        <a href="http://localhost:8201/" target="_blank">Catalog API ↗</a>
        <a class="btn" href="/api/v1/reports/export/csv">Export CSV</a>
      </nav>
    </header>
    <div class="mono" style="font-size:11px;color:#ff6a1a;letter-spacing:.14em">ASP.NET CORE 10 • EF CORE • POSTGRESQL • RFC-4180 CSV</div>
    <h1 style="margin:6px 0 8px;font-size:clamp(1.6rem,3.4vw,2.3rem)">Enterprise Reporting &amp; Audit Console</h1>
    <p class="muted" style="margin:0">Ringkasan revenue, daftar laporan keuangan, audit log, dan ekspor CSV otomatis.</p>
    <div class="kpis">
      <div class="glass card"><div class="mono muted" style="font-size:11px">TOTAL REPORTS</div><div class="val" id="k-cnt">-</div></div>
      <div class="glass card"><div class="mono muted" style="font-size:11px">TOTAL REVENUE</div><div class="val" id="k-rev">-</div></div>
      <div class="glass card"><div class="mono muted" style="font-size:11px">STORAGE</div><div class="val" id="k-store" style="font-size:20px">-</div></div>
    </div>
    <section class="glass card">
      <h2 style="margin:0 0 12px;font-size:16.5px">Daftar Laporan</h2>
      <div class="wrap"><table><thead><tr><th>Kode</th><th>Judul</th><th>Departemen</th><th>Status</th><th>Nominal</th></tr></thead><tbody id="tb"></tbody></table></div>
    </section>
  </div>
  <script>
    fetch('/api/v1/reports').then(r=>r.json()).then(d=>{
      document.getElementById('k-cnt').textContent = (d.data||[]).length;
      document.getElementById('k-store').textContent = d.storage ?? '-';
      document.getElementById('s-store').textContent = 'storage: ' + (d.storage ?? '-');
      const sum = (d.data||[]).reduce((a,x)=>a+(Number(x.amountIdr)||0),0);
      document.getElementById('k-rev').textContent = 'Rp ' + sum.toLocaleString('id-ID');
      document.getElementById('tb').innerHTML = (d.data||[]).map(r=>`<tr><td class="mono" style="color:#ffb020">${r.code}</td><td>${r.title}</td><td>${r.department}</td><td class="mono">${r.status}</td><td class="mono">Rp ${Number(r.amountIdr).toLocaleString('id-ID')}</td></tr>`).join('');
    }).catch(()=>{});
  </script>
</body>
</html>
""", "text/html; charset=utf-8"));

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
