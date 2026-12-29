# Dashboard Data Contract Final v1.0

## 1. Executive Summary
This document finalizes the Data Contract for the locked CHECKBOOK ERP Dashboard Architecture v1.0. 
Following a strict evidence-first audit of the backend repository, several critical contracts have been finalized and verified against actual database and service capabilities. 

Crucially, **Business Timezone** handling is absent from the backend architecture, and **DueDate** tracking for invoices does not exist. These are formalized as domain gaps. The dashboard implementation must rely on the verified backend rules (e.g., using `InvoiceDate` for Ageing) and construct optimized API endpoints for trends and KPIs, as reusing heavy reporting services (like `ProfitAndLossService`) for simple KPI cards would cause unacceptable performance degradation.

---

## 2. Business Timezone Contract
**Status:** `UNVERIFIED` (Domain Gap)

- **Business Timezone**: UNVERIFIED (No system-wide or company-level timezone config exists).
- **Source**: N/A.
- **Authoritative owner**: N/A.
- **Business Date calculation**: The backend currently mixes `DateTime.UtcNow.Date` for fallbacks and relies on frontend-supplied `fromDate`/`toDate` for reports.
- **Date boundary**: Completely dependent on the client's local timezone when passing query parameters.
- **UTC conversion rule**: None established.
- **Company-specific timezone support**: MISSING.
- **Current default timezone**: UTC (Server-side).

**Final Rule / Preferred Conceptual Model:**
```text
Business Timezone -> Backend calculates business date/range -> Company + FY filtering -> Dashboard query
```
*Action:* A timezone configuration must be introduced in the `Company` entity in a future phase. For V1, the Dashboard will rely on backend-resolved UTC dates or explicitly passed date boundaries, but Flutter MUST NOT perform local date-shifting to simulate accounting boundaries.

**Today's Sales Final Contract:**
```text
Today's Sales
=
Posted Sales (InvoiceType == "Sales" && !IsCancelled)
within backend-resolved business date boundaries
within Company + FY scope
excluding cancelled transactions
```
*Status: CONDITIONAL READY* (Requires new endpoint to execute securely).

---

## 3. Ageing Contract
**Status:** `VERIFIED` (InvoiceDate based) | `MISSING` (DueDate support)

- **Authoritative ageing date**: `InvoiceDate`
- **Evidence**: `Invoice.cs` does not contain a `DueDate` or `PaymentTerms` field. `OutstandingService.cs` calculates balances natively but has no concept of maturity dates.
- **DueDate support**: MISSING.
- **Payment terms support**: MISSING.
- **Outstanding balance source**: `OutstandingService`.
- **Allocation source**: Journal line cross-allocations (`jl.InvoiceId`).
- **Company scope**: VERIFIED (`i.CompanyId == companyId`).
- **FY scope**: VERIFIED (Outstanding intentionally spans across FYs; balances are carried forward).
- **Ageing calculation**: `AgeingDate - InvoiceDate`.
- **Overdue definition**: Any unpaid invoice amount (Age > 0 days).

**Final Rule:** Ageing metrics (0-30, 31-60, etc.) must be calculated using `InvoiceDate`.

---

## 4. Purchase Trend Contract
**Status:** `MISSING`

- **Purchase source**: `Invoice` table.
- **Purchase definition**: `InvoiceType == "Purchase"`.
- **Purchase return treatment**: `InvoiceType == "PurchaseReturn"` (must be subtracted to show Net Purchase Trend).
- **Posted rule**: implicitly posted upon creation; filter by `!IsCancelled`.
- **Cancelled rule**: Excluded.
- **Company scope**: VERIFIED.
- **FY scope**: VERIFIED.
- **Business date**: `InvoiceDate`.
- **Aggregation**: MISSING. No `PurchaseReportService` exists.
- **Date granularity**: MISSING.

**Final Rule:**
A new `PROPOSED` trend service is required. Reusing existing APIs is impossible because a Purchase summary API does not exist. The new trend API must aggregate `Purchase` minus `PurchaseReturn` grouped by Day/Month.

---

## 5. Profit Trend Contract
**Status:** `MISSING` (Time-series capability)

- **Profit definition**: `(Gross Profit + Indirect Income) - (Gross Loss + Indirect Expense)` based on Universal Net Balance.
- **Revenue source**: Accounts grouped under "Direct Incomes" and "Indirect Incomes".
- **Purchase/COGS treatment**: Accounts under "Direct Expenses". Inventory valuation is automatically handled by the perpetual FIFO engine (`COGS` account).
- **Inventory valuation dependency**: Perpetual inventory (FIFO layers).
- **Indirect income/expense**: Sourced natively via `TrialBalanceService`.
- **Posted rule**: Trial Balance natively filters `JournalStatus.Posted`.
- **Cancelled rule**: Cancelled journals (`IsCancelled = true` / `Reversed`) are ignored by Trial Balance.
- **Company scope**: VERIFIED.
- **FY scope**: VERIFIED.
- **Business date**: `VoucherDate`.

**Critical Reconciliation Requirement:**
```text
Dashboard Profit MUST EXACTLY EQUAL Authoritative P&L Profit
```
(For identical Company, FY, Date range, and Posted rules).

**Final Rule:**
Time-series P&L (Profit Trend) cannot be safely derived in Flutter. A `PROPOSED` backend optimized SQL aggregation endpoint must be created to accurately plot profit over time without invoking the heavy `TrialBalanceService` in a loop.

---

## 6. /dashboard/init Contract
**Status:** `PROPOSED`

**Request:**
```http
GET /api/dashboard/init?businessDate={date}
```
Requires authoritative `CompanyId` extracted from the JWT token. Frontend cannot override `CompanyId`.

**Response:**
```json
{
  "kpis": { ... },
  "pendingActions": { ... },
  "cashBank": { ... },
  "inventoryAlerts": { ... }
}
```

**Error behavior:**
- `401 Unauthorized` / `403 Forbidden` (Auth failure).
- `422 Unprocessable Entity` (Invalid FY or Business Date).
- `500 Internal Server Error` (Backend failure).

**Partial failure:**
The `/init` payload must succeed or fail as a single atomic response to guarantee dashboard integrity. Lazy-loaded widgets (Trends, Recent Transactions) will manage their own isolated failure states.

---

## 7. DTO Contract
*All DTO names are PROPOSED based on existing architectural conventions.*

- `DashboardInitDto` (Root wrapper)
- `DashboardKpiDto` (Today's Sales, Monthly Sales, Net Profit, Stock Value)
- `DashboardPendingActionDto` (Unposted Vouchers, Overdue Receivables)
- `DashboardCashBankDto` (Total Cash, Total Bank)
- `DashboardInventoryAlertDto` (Low Stock item counts)
- `DashboardTrendPointDto` (Date, SalesAmount, PurchaseAmount, ProfitAmount)
- `DashboardRecentTransactionDto` (Re-using/mapping from `DaybookEntryDto`)

---

## 8. API Reuse Matrix
| Requirement | Existing API | Action | Reason |
|---|---|---|---|
| KPIs | N/A | **NEW ENDPOINT** | Existing reports (`.ToListAsync()`) are too heavy for single scalars. |
| Pending Actions | N/A | **NEW ENDPOINT** | No existing unified count API. |
| Ageing Data | `/api/reports/outstanding` | **REUSE** | Highly accurate; wrap in aggregation. |
| Sales Trend | `/api/reports/sales/summary` | **REUSE/WRAP** | GroupBy logic exists but needs to be unified with Purchase/Profit. |
| Purchase Trend | N/A | **NEW ENDPOINT** | No purchase report exists. |
| Profit Trend | N/A | **NEW ENDPOINT** | P&L service lacks time-series grouping. |
| Recent Trans. | `/api/reports/accounting/books/daybook` | **REUSE** | Exactly matches the required data, just needs a `take=10` limit. |

---

## 9. Security Scope
**VERIFIED:**
- `CompanyId` is strictly resolved via `User.GetCompanyId()` from JWT claims across all controllers.
- `FinancialYearId` validation must ensure the FY belongs to the authenticated `CompanyId`.
- No frontend-supplied ID can bypass tenant invariants.

---

## 10. Performance Analysis
- **Hazard:** Existing `ProfitAndLossService` and `StockValuationService` pull thousands of rows into memory to calculate totals. If called on every Dashboard load, the server will bottleneck.
- **Fix:** The `PROPOSED` `/api/dashboard/init` MUST use `IQueryable.SumAsync()` or raw SQL scalar queries to fetch totals without materializing lists.

---

## 11. Remaining Domain Gaps
The following locked visual widgets have no backend data support and must be treated as `MISSING` (mocked or hidden in V1):
- **Expiring Stock**: No Batch/Expiry functionality exists in `InventoryLayer`.
- **Pending Cheques**: No Cheque/Bank Reconciliation entity exists.
- **Pending Approvals**: No Voucher approval workflows exist.
- **DueDate/Payment Terms**: Ageing relies solely on `InvoiceDate`.

---

## 12. Final Decision Matrix
| Contract | Status | Evidence | Final Rule | Gap | Required Action |
|---|---|---|---|---|---|
| Business Timezone | UNVERIFIED | No Timezone code | UTC Server Date | No Company Timezone | Future Phase: Add Timezone config. |
| Ageing | VERIFIED | `Invoice` missing DueDate | `AgeingDate - InvoiceDate` | No DueDate field | Lock as InvoiceDate calculation. |
| Purchase Trend | MISSING | No Purchase reports | Sub `PurchaseReturn` from `Purchase` | Missing API | Create `/dashboard/trend`. |
| Profit Trend | MISSING | P&L lacks grouping | Optimized SQL aggregation | Missing API | Create `/dashboard/trend`. |
| `/dashboard/init` | PROPOSED | Heavy `.ToListAsync()` usage | Single fast DTO response | Missing API | Build optimized DashboardService. |

---

## 13. Implementation Readiness
**Status:** `CONDITIONAL READY`

**Next Safest Implementation Sequence:**
1. **Backend**: Implement the highly optimized `DashboardService` for KPIs, returning scalar values.
2. **Backend**: Create `/api/dashboard/init` and `/api/dashboard/trend` controllers.
3. **Frontend**: Scaffold the locked Flutter Dashboard shell with Riverpod FutureProviders.
4. **Integration**: Wire the visual widgets to the unified backend payload.


