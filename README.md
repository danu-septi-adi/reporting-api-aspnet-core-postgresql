# Compastian Group — Reporting & Compliance API (ASP.NET Core 10 + PostgreSQL)

**[English](./README.md) · [Bahasa Indonesia](./README.id.md)**

![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-4169E1?logo=postgresql&logoColor=white)
![EF Core](https://img.shields.io/badge/EF%20Core-LINQ%20Queries-512BD4)
![Docker](https://img.shields.io/badge/Docker-Multi--Stage-2496ED?logo=docker&logoColor=white)
![License](https://img.shields.io/badge/License-MIT-green)

Enterprise **Reporting, Settlement & Compliance Audit API** for the **Compastian Group** ecosystem, built with **ASP.NET Core 10 Minimal API**, **EF Core (`Npgsql.EntityFrameworkCore.PostgreSQL`)**, **high-level LINQ aggregations**, **RFC-4180 CSV export**, and graceful in-memory fallback.

---

## Screenshots (Built-in Reporting Console • `http://localhost:8701/`)

| Desktop (`1440×900`) | Laptop (`1024×768`) |
| :---: | :---: |
| ![Desktop](./docs/screenshots/desktop.jpg) | ![Laptop](./docs/screenshots/laptop.jpg) |
| **Tablet (`768×1024`)** | **Mobile (`390×844` • `☰` Burger • `0px` Overflow)** |
| ![Tablet](./docs/screenshots/tablet.jpg) | ![Mobile](./docs/screenshots/mobile.jpg) |

---

## Business Process Flow

```mermaid
flowchart LR
    Src(["Commerce / Finance / Security"]) -->|"POST /api/v1/reports"| API["ASP.NET Core 10 Reporting API<br/>(:8701)"]
    API -->|"EF Core + Unique Code Index"| PG[("PostgreSQL<br/>(reporting_db)")]
    API -->|"Chronological Audit"| AUD[("audit_logs")]
    Exec(["Executive / Finance / Auditor"]) -->|"GET /api/v1/reports/summary"| API
    Exec -->|"GET /api/v1/reports/export/csv"| CSV["Downloadable CSV Report"]
    Exec -->|"GET /api/v1/audit-logs"| API
```

### System Data Handling Workflow

```mermaid
sequenceDiagram
    actor Client as Dashboard / Finance Ops
    participant API as ASP.NET Core 10 (:8701)
    participant EF as EF Core ReportingDbContext
    participant PG as PostgreSQL (reporting_db)
    participant Mem as In-Memory Seed Fallback

    API->>PG: CanConnectAsync() on Startup
    alt PostgreSQL Reachable
        API->>EF: EnsureCreatedAsync() + Idempotent Seed (5 Reports)
        PG-->>API: storage = "postgresql"
    else PostgreSQL Offline
        API->>Mem: Load GetSeedReports() (5 Reports)
        Mem-->>API: storage = "memory-fallback"
    end

    Client->>API: GET /api/v1/reports/summary
    API->>EF: AsNoTracking() + LINQ GroupBy/Sum/Count
    API-->>Client: 200 OK { storage, totalReports, totalAmountIdr, byType, byStatus }

    Client->>API: POST /api/v1/reports
    API->>EF: Insert ReportRecord + AuditLogRecord (atomic SaveChangesAsync)
    API-->>Client: 201 Created

    Client->>API: GET /api/v1/reports/export/csv
    API-->>Client: text/csv (compastian-reports.csv, RFC-4180 escaped)
```

---

## Endpoints (`:8701`)

| Method | Path | Description |
|---|---|---|
| `GET` | `/health/live` | Liveness probe |
| `GET` | `/health/ready` | Readiness + storage mode + report count |
| `GET` | `/api/v1/reports` | High-level LINQ filtered/sorted query (`type`, `status`, `department`, `search`, `sort`) |
| `GET` | `/api/v1/reports/summary` | LINQ `GroupBy` / `Sum` / `Count` executive aggregation |
| `GET` | `/api/v1/reports/export/csv` | Stream downloadable RFC-4180 CSV report |
| `POST` | `/api/v1/reports` | Create report + append chronological `AuditLogRecord` |
| `GET` | `/api/v1/audit-logs` | Latest 100 audit trail entries |

## Setup Tutorial

### Option A — With Docker (Recommended)

**Prerequisites:** Docker Desktop / Docker Engine + Compose v2.

```bash
# 1. Clone repo
git clone https://github.com/danu-septi-adi/reporting-api-aspnet-core-postgresql.git
cd reporting-api-aspnet-core-postgresql

# 2. Create shared ecosystem network (once)
docker network create compastian_mesh

# 3. Build and start ASP.NET Core 10 Reporting API (port 8701)
docker compose up -d --build
```

### Option B — Without Docker (Local .NET 10 SDK or Release Build)

**Prerequisites:** .NET `10.0` SDK / Runtime (PostgreSQL optional — automatically uses `memory-fallback` when offline).

```powershell
# Run directly from source
cd reporting
dotnet restore
dotnet run --urls http://localhost:8701

# Or run the pre-built release artifact (from GitHub Releases v0.1.0)
dotnet Compastian.Reporting.dll
```

### Quick Test
- `http://localhost:8701/health/ready`
- `http://localhost:8701/api/v1/reports/summary`
- `http://localhost:8701/api/v1/reports/export/csv`

## License

Released under the **[MIT License](./LICENSE)** © 2026 **Danu Septi Adi (Compastian Group)**.
