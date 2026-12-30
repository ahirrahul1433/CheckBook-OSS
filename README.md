# CheckBook — Open-Source AI Accounting OS for Indian Businesses

**Double-Entry Accounting, FIFO Inventory, GST Compliance, Counter POS & Optional Hybrid AI — built for Indian SMEs, Distributors & Retail Counters.**  
*ભારતીય વેપારીઓ માટે સરળ, ઝડપી અને AI-સંચાલિત GST એકાઉન્ટિંગ અને બિલિંગ ERP.*

[![License: AGPL v3](https://img.shields.io/badge/License-AGPLv3-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0_LTS-purple.svg)](https://dotnet.microsoft.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-17_%2B_pgvector-336791.svg)](https://www.postgresql.org/)
[![Flutter](https://img.shields.io/badge/Flutter-3.x-02569B.svg)](https://flutter.dev/)

**[Why CheckBook?](#why-checkbook)** · **[Screenshots](#demo-screenshots)** · **[Docker Quickstart](#1-command-docker-quickstart)** · **[Testing](#testing)** · **[Discussions](https://github.com/ahirrahul1433/CheckBook-OSS/discussions)**

<p align="center">
  <img src="docs/screenshots/demo.gif" alt="CheckBook — Open-Source AI Accounting OS Live Demo" width="100%" />
</p>

---

## Why CheckBook?

| Capability | **CheckBook-OSS** | **Legacy Desktop ERP (Tally/Busy)** | **Cloud SaaS Accounting** |
| :--- | :--- | :--- | :--- |
| **Cost** | Free & open-source (`AGPL-3.0`); zero per-seat fees | Paid annual renewals / TSS per-seat licenses | Recurring monthly SaaS fees per user/entity |
| **Data Ownership** | 100% self-hosted on your own PostgreSQL 17 database | Proprietary local files; hard to query/automate | Vendor-hosted cloud; lock-in & export limits |
| **Indian GST & e-Invoice** | Built-in GSTR-1/3B, Rule 88A, Sandbox/NIC IRN & QR, e-Way JSON | Mature GST, often gated behind paid renewals/add-ons | Built-in GST, gated behind higher pricing tiers |
| **Multi-Platform** | Flutter Desktop (Windows), Web SPA & Android | Windows-only (remote access via paid add-ons) | Browser-only; no local desktop ownership |
| **Offline Hybrid AI** | Optional `None` (deterministic), local **Ollama**, or **Gemini** | None / third-party plugins only | Cloud-only AI; requires uploading ledger data |

---

## Tech Stack

- **Backend**: ASP.NET Core **10.0 LTS** (Clean Architecture + EF Core + Npgsql)
- **Database**: **PostgreSQL 17 + `pgvector`** (`pgvector/pgvector:pg17`)
- **Frontend**: **Flutter 3.x** (Windows Desktop, Web SPA, Android) with Riverpod & Material UI
- **AI Engine**: Optional **Hybrid AI** (`None` / Deterministic offline-first, local **Ollama**, **Google Gemini**, or BYOK OpenAI/Anthropic endpoints)

```mermaid
flowchart LR
    UI["Flutter Desktop / Web / Android"] -->|REST + JWT| API["ASP.NET Core 10 Clean Architecture"]
    API --> DB["PostgreSQL 17 + pgvector"]
    API -.->|Optional Hybrid AI| AI["Deterministic / Local Ollama / Gemini BYOK"]
```

---

## Key Features

### 1. Core Accounting & Double-Entry Engine
- **Strict Double-Entry Invariant**: EF Core & PostgreSQL constraints guarantee `Total Debit == Total Credit` on every posted journal.
- **Immutable Posted Ledger**: Posted vouchers cannot be silently edited or deleted — full **Reversal & Amendment** workflow with MCA-compliant `AuditLog` diffs.
- **Multi-Company & Flexible Financial Years**: Company isolation (`ITenantEntity`), year-end closing, and opening balance carry-forward.
- **Vouchers & Banking**: Payment, Receipt, Contra, Journal, Credit Note, Debit Note, Quick Voucher Register, and Bank Reconciliation (CSV & rule-based matching).

### 2. Indian GST Compliance & Statutory Controls
- **Full GST Engine**: Auto CGST + SGST (intra-state) vs IGST (inter-state), Cess (%), Reverse Charge Mechanism (RCM), and Export Under LUT.
- **GST Reports**: GSTR-1, GSTR-3B, HSN Summary, ITC Register (`Eligible` / `Ineligible` / `Blocked`), and Rule 88A ITC Offset Wizard.
- **e-Invoice & e-Way Bill**: NIC/Sandbox IRN, Ack No/Date, Signed QR code on A4/A5/80mm invoices, NIC e-Way Bill JSON export, and IMS Action tagging.
- **Direct Tax & Compliance**: TDS/TCS registers, Fixed Assets & WDV Depreciation (Sec 32), Sec 40A(3) & Sec 269ST cash limit warnings.

### 3. Inventory, Batches & Multi-Warehouse FIFO
- **Strict FIFO Costing**: Exact `InventoryLayer` & `FIFOAllocation` tracking per product and warehouse, with COGS auto-posting.
- **FMCG / Pharma Ready**: Batch No, Mfg/Expiry Date alerts, Units-per-Box conversions, Party-wise Price Lists & `Buy X Get Y Free` schemes.

### 4. Sales, Purchases, Order Cycle & Counter POS
- **Order-to-Cash & Procure-to-Pay**: Quotations, Sales Orders, Delivery Challans, Purchase Orders, and GRNs with 1-click invoice conversion.
- **Counter POS**: Cashier shifts with Z-Report, barcode quick-add, `Tax-Incl (MRP)` mode, split Cash/UPI/Card settlement, and 80mm thermal PDF printing.
- **Recurring Invoices & Custom Print Designer**: Monthly/Quarterly/Yearly templates, A4/A5/80mm layouts, and UPI QR codes.

### 5. Optional Hybrid AI & Owner Approval Queue
- **100% Offline Capable**: Runs with `AI_PROVIDER=None` (deterministic parsers), local **Ollama**, or **Google Gemini** (`AI_PROVIDER=Gemini|Hybrid`).
- **AI Draft Inbox & CFO Copilot**: Ingest Bank SMS, order text, purchase bill photos/PDFs, and statements into reviewable drafts before posting.

---

## 1-Command Docker Quickstart

```bash
# 1. Configure environment
cp .env.example .env
# Edit .env and replace all CHANGE_ME_* values (POSTGRES_PASSWORD, JWT_KEY, DATA_PROTECTION_KEY, BOOTSTRAP_ADMIN_PASSWORD)

# 2. Start PostgreSQL 17 (pgvector) + CheckBook API (+ embedded Flutter Web)
docker compose up -d --build

# 3. Verify health
curl http://localhost:8080/health/live
curl http://localhost:8080/health/ready
```

When `SEED_DEMO_COMPANY=true` is enabled on an empty database, CheckBook seeds a fictional **`Demo Traders`** company (`Ahmedabad, Gujarat`, GSTIN `24AAAAA0000A1Z5`) with 5 sample items, 5 sample parties, and 5 sample GST invoices so you can explore the full ERP immediately.

### First Login

- **Web App URL**: `http://localhost:8080`
- **Username**: `superadmin` (default `BOOTSTRAP_ADMIN_USERNAME` from `.env`)
- **Password**: The `BOOTSTRAP_ADMIN_PASSWORD` value you configured in `.env` (minimum 24 characters; created automatically on first startup when `BOOTSTRAP_ADMIN_ENABLED=true` on an empty database)

---

## Local Development (.NET 10 + Flutter)

1. **Configure API**:
   ```bash
   cp src/CheckBook.API/appsettings.Example.json src/CheckBook.API/appsettings.Development.json
   # Update appsettings.Development.json with your local PostgreSQL credentials and a 32+ char Jwt:Key
   ```
2. **Run Backend API**:
   ```bash
   dotnet run --project src/CheckBook.API/CheckBook.API.csproj
   ```
3. **Run Flutter Frontend**:
   ```bash
   cd frontend/checkbook
   flutter pub get
   flutter run -d windows   # or macos / linux / chrome
   ```

> **First Login (Local Dev)**: On an empty database, set `BOOTSTRAP_ADMIN_ENABLED=true` and a 24+ character `BOOTSTRAP_ADMIN_PASSWORD` in `appsettings.Development.json` (or environment variables), then log in with `superadmin` (or `BOOTSTRAP_ADMIN_USERNAME`) and that password.

---

## Demo Screenshots

| Dashboard | GST Sales Invoice |
| :---: | :---: |
| ![Dashboard](docs/screenshots/dashboard.png) | ![GST Sales Invoice](docs/screenshots/gst-sales-invoice.png) |

| Counter POS & Z-Report | AI Draft Inbox |
| :---: | :---: |
| ![Counter POS & Z-Report](docs/screenshots/counter-pos.png) | ![AI Draft Inbox](docs/screenshots/ai-draft-inbox.png) |

---

## Testing

```bash
# Backend Build & Unit Tests
dotnet build CheckBook.sln -c Release --nologo
dotnet test CheckBook.sln -c Release --no-build --nologo --filter "FullyQualifiedName~CheckBook.Tests.Unit"

# Backend PostgreSQL Integration Tests (isolated local checkbook_db_test)
export CHECKBOOK_TEST_CONNECTION="Host=127.0.0.1;Port=5432;Database=checkbook_db_test;Username=postgres;Password=<test_password>"
dotnet test CheckBook.sln -c Release --no-build --nologo --filter "FullyQualifiedName!~CheckBook.Tests.Unit"

# Flutter Static Analysis & Widget Tests
cd frontend/checkbook
flutter analyze --no-pub
flutter test --no-pub
```

---

## License & Commercial Licensing

CheckBook is free, open-source software licensed under the **GNU Affero General Public License v3.0 (AGPL-3.0)** — see [LICENSE](LICENSE) and [LICENSE_HEADER.txt](LICENSE_HEADER.txt).

- Under **AGPLv3**, if you run a modified version of CheckBook as a network service / SaaS or distribute it, you must make the corresponding source code available to users under AGPLv3.
- **Commercial Licensing & Community Support**: Organizations requiring proprietary/closed-source SaaS hosting, OEM white-labeling, or commercial SLA support without AGPLv3 copyleft obligations may request a commercial license from the project maintainers—and everyone is welcome to ask questions or share feedback—via [GitHub Discussions](https://github.com/ahirrahul1433/CheckBook-OSS/discussions).
