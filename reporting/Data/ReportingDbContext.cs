using Microsoft.EntityFrameworkCore;

namespace Compastian.Reporting.Data;

public sealed class ReportRecord
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ReportType { get; set; } = "revenue"; // revenue | settlement | compliance | analytics
    public string Department { get; set; } = "Commerce";
    public string Status { get; set; } = "finalized"; // draft | finalized | audited
    public decimal AmountIdr { get; set; }
    public string Period { get; set; } = "2026-12";
    public string CreatedBy { get; set; } = "system";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AuditLogRecord
{
    public int Id { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Entity { get; set; } = string.Empty;
    public string Actor { get; set; } = "system";
    public string Detail { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options) : DbContext(options)
{
    public DbSet<ReportRecord> Reports => Set<ReportRecord>();
    public DbSet<AuditLogRecord> AuditLogs => Set<AuditLogRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReportRecord>(e =>
        {
            e.ToTable("reports");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.ReportType);
            e.HasIndex(x => x.Status);
            e.Property(x => x.AmountIdr).HasPrecision(18, 2);
        });

        modelBuilder.Entity<AuditLogRecord>(e =>
        {
            e.ToTable("audit_logs");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.OccurredAt);
        });
    }

    public static List<ReportRecord> GetSeedReports() =>
    [
        new() { Id = 1, Code = "RPT-2026-001", Title = "Rekap Penjualan Layanan Web & Landing Page", ReportType = "revenue", Department = "Marketplace", Status = "finalized", AmountIdr = 18500000m, Period = "2026-12", CreatedBy = "commerce-billing", CreatedAt = DateTimeOffset.UtcNow.AddDays(-6) },
        new() { Id = 2, Code = "RPT-2026-002", Title = "Settlement Paket Enterprise ERP & CRM", ReportType = "settlement", Department = "Enterprise", Status = "audited", AmountIdr = 22500000m, Period = "2026-12", CreatedBy = "finance-ops", CreatedAt = DateTimeOffset.UtcNow.AddDays(-4) },
        new() { Id = 3, Code = "RPT-2026-003", Title = "Pendapatan Bot Telegram & Otomatisasi", ReportType = "revenue", Department = "Automation", Status = "finalized", AmountIdr = 7500000m, Period = "2026-12", CreatedBy = "commerce-billing", CreatedAt = DateTimeOffset.UtcNow.AddDays(-3) },
        new() { Id = 4, Code = "RPT-2026-004", Title = "Audit Kepatuhan Keamanan & Akses OIDC", ReportType = "compliance", Department = "Security", Status = "audited", AmountIdr = 0m, Period = "2026-12", CreatedBy = "sec-compliance", CreatedAt = DateTimeOffset.UtcNow.AddDays(-2) },
        new() { Id = 5, Code = "RPT-2026-005", Title = "Laporan Performa Aplikasi Publik (D-Slim, TVKu, Ketuk2x)", ReportType = "analytics", Department = "AI & Data", Status = "finalized", AmountIdr = 0m, Period = "2026-12", CreatedBy = "ai-analytics", CreatedAt = DateTimeOffset.UtcNow.AddDays(-1) },
    ];
}
