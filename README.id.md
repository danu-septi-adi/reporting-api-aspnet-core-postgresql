# Compastian Group — Reporting & Compliance API (ASP.NET Core 10 + PostgreSQL)

**[English](./README.md) · [Bahasa Indonesia](./README.id.md)**

Layanan pelaporan revenue, audit log, dan ekspor CSV (RFC-4180) untuk ekosistem **Compastian Group**, dibangun dengan ASP.NET Core 10 Minimal API dan EF Core (`Npgsql`). Mendukung fallback `memory-fallback` saat PostgreSQL belum aktif.

## Tampilan Reporting Console (4 Viewport • `overflow=0px`)

| Desktop (`1440×900`) | Laptop (`1024×768`) |
| :---: | :---: |
| ![Desktop](./docs/screenshots/desktop.jpg) | ![Laptop](./docs/screenshots/laptop.jpg) |
| **Tablet (`768×1024`)** | **Mobile (`390×844` • Menu Burger)** |
| ![Tablet](./docs/screenshots/tablet.jpg) | ![Mobile](./docs/screenshots/mobile.jpg) |

## Fitur Utama

- **Console UI Bawaan (`GET /`):** Menampilkan logo resmi `/brand/*`, total laporan (`5` seed awal), total revenue (`Rp 48.500.000`), tabel laporan, tombol ekspor CSV, dan menu burger mobile.
- **Query LINQ EF Core:** Endpoint `/api/v1/reports`, `/api/v1/reports/summary`, `/api/v1/reports/export/csv`, dan `/api/v1/audit-logs`.

## Cara Menjalankan

### Opsi A — Dengan Docker
```bash
git clone https://github.com/danu-septi-adi/reporting-api-aspnet-core-postgresql.git
cd reporting-api-aspnet-core-postgresql
docker network create compastian_mesh
docker compose up -d --build
```

### Opsi B — Tanpa Docker (.NET 10 SDK)
```bash
git clone https://github.com/danu-septi-adi/reporting-api-aspnet-core-postgresql.git
cd reporting-api-aspnet-core-postgresql/reporting
dotnet build -c Release
dotnet bin/Release/net10.0/Compastian.Reporting.dll
```

## Lisensi
MIT License © 2026 **Danu Septi Adi (Compastian Group)**.
