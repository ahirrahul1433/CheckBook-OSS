# Flutter Dashboard Implementation v1.0

## Status: PHASE 11C PART 2 COMPLETE

### Architecture
The Dashboard relies heavily on Riverpod for state management and Dio for networking. The primary shell `DashboardShell` routes to `DashboardScreen` which handles the layout and loading state of the dashboard components. 
- The UI uses hybrid loading: `DashboardInitDto` provides fast scalars for initial render.
- The `TrendChart` widget lazy-loads the `dashboardTrendProvider('Monthly')` independently to prevent blocking the main paint.
- All backend calculations are trusted. Flutter is strictly presentation-only. No accounting calculations (e.g., net profit math) exist in Flutter.

### API Mapping
- `GET /api/dashboard/init` mapped to `dashboardInitProvider` (returns `DashboardInitDto`).
- `GET /api/dashboard/trend?period=Monthly` mapped to `dashboardTrendProvider` (returns `List<DashboardTrendPointDto>`).
- Authentication Context: `CompanyId` and `FinancialYearId` are sourced implicitly from the `Authorization: Bearer {token}` backend resolution. No IDs are overridden or passed in the GET requests.

### Responsive Rules
Desktop First approach implemented using `LayoutBuilder`:
- **Desktop (>=1200px)**: 8 KPIs rendered in a 4-column layout (`GridView.count` 4). Charts, Pending Actions, and Alerts render in Row structures.
- **Tablet (600px - 900px)**: 8 KPIs rendered in a 2-column layout. Charts and Alerts stack vertically.
- **Mobile (<600px)**: Single column fluid layout.

### Loading / Error / Empty States
- Using Riverpod `.when()` for async operations.
- `loading`: Clean `CircularProgressIndicator`.
- `error`: Clean textual error rendering for robust debugging.
- `empty`: `TrendChart` gracefully handles `data.isEmpty` by rendering "No trend data available."
- `Unavailable` domains render as greyed-out visual placeholders avoiding fake metrics.

### Navigation / Drill-down Mapping
- `QuickActions` F2-F5 visually defined. Drill-down routes remain disconnected pending individual module implementation (e.g. Sales, Purchases).

### Known Domain Gaps
The following have been mapped to `_buildUnavailable` or marked as visual fakes pending backend API expansion:
- Expiring Stock
- Fast Moving Products
- Receivable Ageing
- Payable Ageing
- Top Customers
- Pending Cheques
- Pending Approvals
- Recent Transactions
