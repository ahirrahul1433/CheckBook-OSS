# CheckBook ERP Accounting Engine — Independent Forensic Audit

**Audit date:** 2026-12-10 (Asia/Kolkata)  
**Repository:** CheckBook-OSS  
**Scope:** Current source, EF model/configuration/migrations, tests, and safe build/test execution. Production source, migrations, and databases were not modified.

## 1. Executive Summary

The repository contains a real double-entry posting model with service validation, EF save-time invariants, PostgreSQL constraints for nonnegative/single-sided journal lines, company-scoped foreign keys, posted-journal immutability, reversals, and transaction use in key flows. Targeted accounting unit tests passed. Those controls are meaningful but do not establish full production-grade correctness.

Static review confirms material issues: return invoice types are routed to the opposite party-side outstanding report; opening party balances are posted as unallocated journal lines that invoice-only ageing/outstanding never reads; FY close classifies P&L accounts differently from P&L reports; and a new account can store a negative opening balance without creating a journal. Concurrent allocation and duplicate concurrent FY close remain concrete race risks, not dynamically reproduced.

The cash invoice hypothesis was independently checked and is **not reproduced**: invoice lines carry InvoiceId, but the outstanding query sums only the party account. Cash account lines are not included in the party balance, so that path yields zero positive outstanding (though paid invoice visibility when outstandingOnly=false should be specified/tested).

No PostgreSQL test connection was configured, so no integration tests, migration application/validation, concurrency tests, or golden dataset runtime reconciliation were performed. Flutter tests were started and interrupted after producing no output. GST, inventory and report conclusions below are source-level unless marked executed.

**Assessment:** Not ready to serve as the sole books of record for Indian SMEs until confirmed outstanding/FY defects are corrected and the PostgreSQL lifecycle suite is executed.

## 2. Architecture Map

| Area | Current implementation | Evidence |
|---|---|---|
| Accounting entities | Account, AccountGroup, FinancialYear, Journal, JournalLine, JournalStatus, AccountNature | src/CheckBook.Domain/Accounting |
| Chart/hierarchy | Account.AccountGroup string plus ParentAccountId; AccountGroup separately stores Nature and ParentGroupName | Domain/Accounting/Account.cs:10-22; AccountGroup.cs:6-18 |
| Voucher engine | VoucherService drafts, validates, posts and reverses; Receipt, Payment, Contra, CreditNote, DebitNote, Journal types | Infrastructure/Accounting/Services/VoucherService.cs |
| Sales/purchase | Unified InvoiceService partials; direct posted journal creation, tax and inventory branches | Infrastructure/Sales/Services/InvoiceService*.cs |
| Party ledger | Party maps to Account; LedgerService/BooksService use journal lines | Masters/Services/PartyService.cs; Accounting/Services/LedgerService.cs |
| Outstanding/ageing | Derived from noncancelled invoices and posted/reversed journal lines carrying InvoiceId | Accounting/Services/OutstandingService.cs:17-81 |
| Opening balance | Party and Account store opening value/type; services create separate opening journal against equity | Masters/Services/PartyService.cs:493-675; AccountService.cs:89-154 |
| FY lifecycle | Apr–Mar seed; FinancialYearAdminService closes and carries balances/retained earnings into opening journal | Accounting/Services/FinancialYearSeedService.cs; Masters/Services/FinancialYearAdminService.cs:164-305 |
| Inventory | Product stock, FIFO layers/allocations, adjustments/transfers, invoice stock posting and COGS | Domain/Inventory; Sales/Services/InvoiceService.Inventory.cs; Inventory/Services |
| GST | CGST/SGST/IGST input/output, cess and purchase RCM posting; separate reports and e-invoice provider | Sales/Services/InvoiceService.Accounting.cs:215-260,681-684,747-760; Reports/Taxation |
| Reporting | Trial balance, P&L, balance sheet, ledger/books, GST and stock reports | Infrastructure/Accounting/Services; Reports |
| Reversal/cancel | Posted voucher creates paired reversal; invoice cancellation reverses inventory/journal then marks cancelled | VoucherService.cs:408+; Sales/Services/InvoiceService.Commands.cs:433-493 |
| Audit/control | SaveChanges balancing and immutability checks; audit logs and audited-document locks | Persistence/ApplicationDbContext.cs:367-631 |

### Transaction flow

    Invoice / Voucher / Opening Balance
      → DTO/date/party/account/FY validation
      → invoice journal construction or voucher draft
      → posting revalidation / invoice atomic operation
      → posted Journal + JournalLines (optional InvoiceId)
      → ledger and trial balance
      → P&L / balance sheet / books / outstanding / ageing

This is not one shared posting boundary: invoices directly create posted journals, generic vouchers create drafts then post, and opening services post journals independently. Outstanding is recalculated from invoice-tagged lines. Classification uses group strings, group metadata, hard-coded account codes and report heuristics. Inventory maintains product CurrentStock alongside FIFO layer/allocation state.

## 3. Posting Controls and Database Evidence

VoucherService rejects negative, zero and dual-sided lines; unbalanced totals and fewer than two lines; wrong-company accounts/FY, out-of-FY dates, closed FY, inactive accounts and cancelled invoice allocation (VoucherService.cs:25-93,141-173). Posting starts a transaction and revalidates (VoucherService.cs:266-323). Composite company-scoped keys are configured for journal/FY and journal-line/account (Persistence/Configurations/JournalConfiguration.cs:11-17; JournalLineConfiguration.cs:11-21).

ApplicationDbContext checks debit=credit on save (Persistence/ApplicationDbContext.cs:367-477), prevents posted journal deletion and protects impact fields/lines (486-629). Migration 20260825163719_DoubleEntryCheckConstraints adds nonnegative and single-sided checks. Journal voucher number has a filtered unique index for posted, non-opening, non-reversal vouchers (JournalConfiguration.cs:27-30); EF xmin row version is configured.

Database limits: row constraints do not enforce minimum two lines, nonzero journal total, aggregate balancing, account active status, FY/date range or invoice allocation totals. Those rely on application hooks. Allocation validates an aggregate and then posts without locking the invoice or using serializable/advisory locking (VoucherService.cs:115-173,266-320). Journal xmin does not serialize separate vouchers against one invoice.

## 4. Findings

### F-01 — Return invoices are routed to the opposite outstanding reports

- **Severity/status:** High / CONFIRMED by static call path.
- **Evidence:** OutstandingService.cs:141-148. Return posting uses the document party account in InvoiceService.Accounting.cs return branches (780+).
- **Root cause:** Customer outstanding includes PurchaseReturn; supplier outstanding includes SalesReturn. A purchase return affects a supplier balance; a sales return affects a customer balance.
- **Reproduction:** Create SalesReturn against customer and PurchaseReturn against supplier; query both outstanding endpoints.
- **Expected:** Each note reduces/adjusts the same party’s receivable/payable, with explicit credit allocation.
- **Actual:** Return document appears in the opposite party-side report filter.
- **Financial impact:** Misrouted party ageing and receivable/payable totals; credit balances may appear in the wrong population.
- **Correction/regression:** Use party role and signed account movement; test returns against customer/supplier and reconcile control accounts, invoice outstanding and both ageing reports.

### F-02 — FY close and P&L use inconsistent group classification

- **Severity/status:** High / CONFIRMED.
- **Evidence:** ProfitAndLossService.cs:47-55,78-102 loads Nature/ParentGroupName and calls metadata-aware classifier. FinancialYearAdminService.cs:204-223 calls only IsPnLGroup(row.AccountGroup). The overloads differ in AccountingGroupHelper.cs:20-36,77-99.
- **Root cause:** FY close omits group metadata. A custom group named “Operating Revenue” with Nature=Income may be included by reports but missed by close’s string heuristic.
- **Reproduction:** Post a credit to such a custom group, close FY, inspect opening journal.
- **Expected:** Income/expense closes to retained earnings; only balance-sheet items carry forward.
- **Actual:** It can carry as a balance and be omitted from netProfit.
- **Financial impact:** Retained earnings and next-year opening misstated; P&L balance can persist on the next-year balance sheet.
- **Correction/regression:** One shared metadata-backed classifier; test custom nested groups through P&L, close, next-year TB and balance-sheet equation.

### F-03 — Negative account opening balance may be stored without a journal

- **Severity/status:** High / CONFIRMED.
- **Evidence:** AccountService.cs:139-153 creates an opening journal only if OpeningBalance > 0; Account.cs:19-20 has no sign constraint. TB reads journal lines (TrialBalanceService.cs:37-57). Upsert helper supports signed values (AccountService.cs:273-279).
- **Root cause:** Create path bypasses a helper capable of signed balances and does not reject negative input.
- **Reproduction:** Create non-party account with OpeningBalance=-100; inspect master and TB.
- **Expected:** Reject inconsistent sign convention or post the matching opening entry.
- **Actual:** Master can hold -100 while no journal is created; TB does not read that field.
- **Financial impact:** Opening omitted from GL/TB and books may not reconcile.
- **Correction/regression:** Normalize magnitude plus Dr/Cr or reject; test signed Dr/Cr values against journal and TB.

### F-04 — Opening party balances are absent from invoice outstanding/ageing

- **Severity/status:** High / CONFIRMED.
- **Evidence:** PartyService.cs:353-356,648-675 posts opening journal with party account but no InvoiceId. OutstandingService.cs:17-21,54-60 starts from invoice rows and aggregates only invoice-tagged lines.
- **Root cause:** Outstanding is invoice-centric and has no opening/legacy open-item representation.
- **Reproduction:** Create customer with ₹10,000 opening debit and request outstanding/ageing before invoices.
- **Expected:** Include a dated opening item or clearly report it as on-account opening receivable.
- **Actual:** Ledger/TB can show the debit; invoice outstanding/ageing has no corresponding bill.
- **Financial impact:** Control-account total and ageing total diverge; collections omit migrated balances.
- **Correction/regression:** First-class opening open item with due-date/allocation rules; reconcile it to control-account balance before/after receipt and FY carry.

### F-05 — Concurrent invoice allocations can exceed the eligible balance

- **Severity/status:** High / RISK; not dynamically reproduced.
- **Evidence:** Aggregate read/check at VoucherService.cs:115-173; transaction starts at :266-270; no invoice lock or serializable/advisory lock before validation.
- **Root cause:** Two transactions can both observe the same available amount and post separate vouchers.
- **Reproduction:** Invoice outstanding ₹1,000; concurrently post two ₹700 receipts.
- **Expected:** One allocation commits; other rejects/retries against remaining ₹300.
- **Actual:** Static flow permits both checks to observe ₹1,000; DB test unavailable.
- **Financial impact:** Negative invoice outstanding and mismatch between cash/AR ledger and open items.
- **Correction/regression:** Lock invoice rows in deterministic order or atomic allocation ledger/update; run parallel PostgreSQL test and assert success total ≤ eligible balance.

### F-06 — FY carry-forward uniqueness is application-only

- **Severity/status:** Medium / RISK.
- **Evidence:** FinancialYearAdminService.cs:236-243 prechecks opening journal then creates at :265-281. JournalConfiguration.cs:27-30 filtered unique index excludes opening journals.
- **Root cause:** Concurrent close requests may pass the precheck before either insert commits. No DB unique invariant ensures one opening journal per company/FY.
- **Reproduction:** Close same FY concurrently toward same next FY.
- **Expected:** One close/opening entry.
- **Actual:** Race not run; application precheck is not an atomic uniqueness guarantee.
- **Financial impact:** Duplicate opening balances could double assets/liabilities/equity.
- **Correction/regression:** Lock source/target FY and add idempotent unique carry-forward key; concurrent PostgreSQL close test.

### F-07 — Classification logic is distributed across fallbacks

- **Severity/status:** Medium / CONFIRMED design risk; impact per custom account not executed.
- **Evidence:** AccountingGroupHelper.cs:77-99 keyword fallback; ProfitAndLossService.cs:84-90 hard-coded code overrides; BalanceSheetService.cs:182-230,323-410 group/name heuristics; FY close uses only string.
- **Root cause:** Hard-coded codes, group metadata, substrings and name heuristics do not constitute one source of truth.
- **Reproduction:** Assign custom/neutral group name with missing or contradictory nature; compare P&L, BS and close.
- **Expected:** Canonical classification; unknown/missing group is surfaced rather than silently bucketed.
- **Actual:** Paths can classify the same account differently; whole custom-group matrix untested.
- **Financial impact:** P&L, asset/liability and retained earnings misclassification.
- **Correction/regression:** Canonical group tree/classifier and table-driven tests across all reports and FY close.

## 5. Previous Finding Verification

| Hypothesis | Verdict | Evidence |
|---|---|---|
| A. Cash invoice counted as outstanding | **NOT REPRODUCED** | Cash counterline has InvoiceId (InvoiceService.Accounting.cs:665,778), but OutstandingService.cs:89-101 totals only party-account lines. Cash settlement uses cash account, so the invoice contributes no positive party outstanding. Visibility with outstandingOnly=false needs runtime contract test. |
| B. Party double-count after FY carry-forward | **NOT REPRODUCED** | TB filters by company/FY; opening journal is in target FY. No normal single-close duplication established. Concurrent close remains F-06 risk. |
| C. Sales/COGS wrong P&L classification | **NOT REPRODUCED for seeded codes** | P&L maps INC001 to direct income and EXP001/EXP006 to direct expense (ProfitAndLossService.cs:84-90); invoice uses these codes (InvoiceService.Accounting.cs:112-124,656-694). Custom groups remain F-02/F-07. |
| D. P&L and FY close classification differ | **CONFIRMED** | Metadata-aware report vs string-only close; F-02. |
| E. Opening carry-forward missing from Dashboard/Ageing | **PARTIALLY CONFIRMED** | Opening party journals have no InvoiceId; Outstanding/ageing enumerate invoices. Dashboard consumes OutstandingService invoice-based figures. Opening still appears in TB/GL. |
| F. Cancelled invoice can receive allocation | **NOT REPRODUCED** | Voucher validation rejects cancelled invoice (VoucherService.cs:101-113,141-149); outstanding excludes it (OutstandingService.cs:19-21). Sequencing race not tested. |
| G. Negative Account OpeningBalance without journal | **CONFIRMED** | Create posts only if value >0 (AccountService.cs:139-153). |
| H. Concurrent allocation over-allocation | **RISK** | No invoice serialization in allocation check/post path; PostgreSQL concurrency test unavailable. |

## 6. Financial Impact Examples

For F-02, assume ₹1,00,000 credit in custom Income group “Operating Revenue” and ₹60,000 expense. Metadata-aware P&L may show ₹40,000 profit. String-only FY close may carry the ₹1,00,000 balance and omit it from netProfit. Opening and retained earnings can diverge materially. This is a code-path illustration, not executed database output.

For F-04, a ₹10,000 opening customer debit appears in ledger/TB but not invoice ageing. Ageing-to-control reconciliation gap is ₹10,000 until represented as an open item.

## 7. Test Execution Results

| Check | Command | Result |
|---|---|---|
| .NET build | dotnet build CheckBook.sln --no-restore | Passed; Domain, Application, Infrastructure and API built. |
| Target accounting unit filter | dotnet test tests/CheckBook.Tests/CheckBook.Tests.csproj --no-build --no-restore --filter "FullyQualifiedName~VoucherServiceTests|FullyQualifiedName~TrialBalanceServiceTests|FullyQualifiedName~ProfitAndLossServiceTests|FullyQualifiedName~BalanceSheetServiceTests|FullyQualifiedName~FinancialYearServiceTests" --logger "console;verbosity=minimal" | Passed 30/30. |
| Broad unit filter | dotnet test tests/CheckBook.Tests/CheckBook.Tests.csproj --no-restore --filter FullyQualifiedName~Unit --logger "console;verbosity=minimal" | 227 passed, 6 failed / 233. Reported failures included Event Log write permission and Data Protection key write permission at C:\Users\Admin\AppData\Local\ASP.NET\DataProtection-Keys. All six remain failed; they are not counted as passed accounting evidence. |
| Accounting PostgreSQL integration filter | dotnet test tests/CheckBook.Tests/CheckBook.Tests.csproj --no-build --no-restore --filter "FullyQualifiedName~Integration.Accounting.DoubleEntryIntegrityTests|FullyQualifiedName~Integration.Accounting.OutstandingIntegrationTests|FullyQualifiedName~Integration.Accounting.VoucherReversalTests" --logger "console;verbosity=minimal" | 0 passed, 15 failed at setup. CHECKBOOK_TEST_CONNECTION unset; guard refused before connecting/migrating. |
| EF migration/model validation | dotnet ef migrations has-pending-model-changes --project src/CheckBook.Infrastructure/CheckBook.Infrastructure.csproj --startup-project src/CheckBook.API/CheckBook.API.csproj --no-build | Not run: dotnet-ef is not installed. |
| Flutter | flutter test | Started, no output, manually interrupted; not verified. |
| Production database | No command issued | Not accessed. |

No executed test validates all requested lifecycle scenarios against PostgreSQL. Test names/source presence were not treated as execution proof.

## 8. Golden Accounting Dataset — Independent Expected Results

One company, one Apr–Mar FY, INR, no round-off. Expected entries/results below are hand-calculated, not actual runtime output.

**Opening:** Cash Dr 100; Bank Dr 400; Stock Dr 200; Customer A Dr 100; Supplier B Cr 200; Capital Cr 600. Opening TB Dr ₹800 = Cr ₹800.

**Transactions:** (1) credit sale ₹1,000 + CGST ₹90 + SGST ₹90; cost ₹300. (2) receipt ₹500. (3) credit stock purchase ₹500 + input CGST ₹45 + SGST ₹45. (4) supplier payment ₹200. (5) cash expense ₹100. (6) sales return ₹100 + tax reversal ₹18 and stock restore at cost ₹30. (7) purchase return ₹50 + input tax reversal ₹9.

**Expected balances:** Bank Dr ₹700; Stock Dr ₹380; AR Dr ₹662 (₹100 opening plus invoice net); AP Cr ₹531; input GST Dr ₹81; output GST Cr ₹162; Capital Cr ₹600; net sales ₹900; COGS ₹270; expense ₹100; net profit ₹530. Assets ₹1,823 = liabilities ₹693 + capital/profit ₹1,130. Profit ₹900 − ₹270 − ₹100 = ₹530. All journals must yield balanced TB.

Invoice open items must reconcile with party controls after separately identifying the ₹100 opening balance and return/credit-note application. Current design omits opening items and misroutes return types. **Actual comparison not performed** because no safe PostgreSQL test connection was configured.

## 9. Financial Reports Accuracy

| Report | Static assessment | Execution |
|---|---|---|
| Trial balance | Posted/reversed journals aggregated by company/FY; opening journals separated; closing sign math implemented. | Target unit suite passed; no PostgreSQL reconciliation. |
| General/party ledger | Journal-line based; opening lines visible; party maps to account. | Not DB verified. |
| Day/cash/bank books | Journal-line books exist; invoice link fallback exists. | Not run. |
| P&L | TB + group metadata and account-code special cases; custom-group mismatch with FY close confirmed. | Unit tests passed; no independent dataset reconcile. |
| Balance sheet | TB plus metadata and group/name heuristics; current-year profit added. Classification divergence possible. | Unit tests passed; no DB equation test. |
| Cash flow | Service exists; methods, cash-equivalent definition, noncash changes and reconciliation not independently demonstrated. | Not verified. |
| Receivable/payable ageing | Invoice-only; omits opening and misroutes returns. | Not run against PostgreSQL. |
| Stock valuation | FIFO/layer and stock statement services exist; no tie-out to GL. | Not verified. |

## 10. Database Integrity Findings

Positive: company-scoped composite FKs; nonnegative/single-sided line constraints; filtered unique document indexes; xmin concurrency metadata; EF save-time balance and immutability checks. Limits: DB does not enforce aggregate balancing/minimum lines/allocation caps; raw SQL/bulk operations may bypass EF hooks; opening-journal uniqueness is not DB-enforced; concurrency not executed. Migration source exists, but applied schema/model parity is not verified without EF tooling/database.

## 11. GST and Inventory

**GST:** Source posts CGST/SGST/IGST output on sales, eligible input tax on purchases, capitalizes ineligible tax into item base, handles a purchase RCM self-post and routes cess/charges. This is evidence of posting branches, not GST compliance. Tax-inclusive/exclusive cases, place-of-supply edge cases, rate-wise reconciliation, RCM eligibility, rounding, statutory notes, filing correctness and production GSTN/e-invoice behavior were not proven. GST report modules and a sandbox e-invoice provider exist. Statutory compliance: **NOT VERIFIED**.

**Inventory:** Source connects stock items to inventory and COGS, checks selected negative-stock cases, and includes FIFO, return and cancellation paths. Invoice operations use transactions, but database rollback/replay, FIFO valuation, multi-warehouse transfer, negative-stock and stock-to-GL reconciliation were not run. Full FIFO/GL correctness: **NOT VERIFIED**.

## 12. Missing Accounting Controls

- Atomic allocation locking/idempotency.
- First-class opening receivable/payable open items and ledger-to-ageing reconciliation.
- One classification source across P&L, BS and FY close.
- Database idempotency for concurrent FY close.
- Uniform opening balance sign normalization and journal guarantee.
- Full PostgreSQL schema/migration validation and transaction-failure testing.
- Repeated transaction/tax rounding policy and currency precision verification.
- Independently reconciled cash flow, inventory valuation and statutory GST reports.

## 13. Prioritized Remediation Roadmap

1. Fix outstanding party-side return/credit behavior; represent opening receivable/payable items; define cash invoice paid/open-item display; reconcile open items to control accounts.
2. Serialize invoice allocations in PostgreSQL and add a concurrent over-allocation regression.
3. Unify classification and reject unknown/contradictory group metadata; test custom nested groups through all statements and close.
4. Normalize and validate opening sign; ensure every accepted value is journaled transactionally.
5. Lock/idempotently constrain carry-forward and test parallel FY close.
6. Run disposable PostgreSQL Golden Dataset/lifecycle tests across TB, GL, P&L, BS, outstanding, GST and inventory.
7. Complete separate statutory GST, inventory costing, cash flow and precision reviews before compliance claims.

## 14. Production Readiness Verdicts

| Component | Verdict | Basis |
|---|---|---|
| Double-entry Accounting Engine | **PASS WITH CONDITIONS** | App/DB controls exist; PostgreSQL invariants not run. |
| Voucher Engine | **PASS WITH CONDITIONS** | Validation, transaction and immutability; allocation concurrency unresolved. |
| Party Ledger | **PASS WITH CONDITIONS** | Ledger exists; opening/control-to-ageing reconciliation absent. |
| Outstanding Engine | **FAIL** | Confirmed return routing and opening-item omission; allocation race risk. |
| Financial Year Engine | **FAIL** | Confirmed classification mismatch; duplicate-close race risk. |
| Financial Reports | **PASS WITH CONDITIONS** | Core services exist; custom classification and end-to-end reconcile gaps. |
| Inventory Accounting | **NOT VERIFIED** | FIFO and stock/GL scenarios not run against PostgreSQL. |
| GST Accounting | **NOT VERIFIED** | Branches exist; statutory scenarios not run. |
| Database Integrity | **PASS WITH CONDITIONS** | Strong controls found; migration/concurrency checks unavailable. |
| Overall Production Readiness | **FAIL** | Material outstanding/FY defects and no end-to-end financial reconciliation. |

## Appendix A — Scenario Coverage

Static coverage means code paths were inspected; it does not mean expected output was executed.

| Scenarios | Static coverage | Actual reconciliation |
|---|---|---|
| Cash/credit sales, GST, discounts, freight, round-off, multiple rates | Invoice branches inspected; cash settled behavior checked; no full rate matrix. | Not verified end-to-end |
| Sales returns, credit notes, cancellation | Return/reversal paths exist; return report routing issue; cancellation check found. | Not verified in PostgreSQL |
| Cash/credit purchases, GST, RCM, ITC, returns/debit notes | Posting branches inspected. | Not verified end-to-end |
| Partial/full receipts/payments, advances, on-account | Voucher allocation inspected; concurrency risk; no complete advance reconciliation. | Not verified |
| FY open/close/carry/reopen | Close/opening source inspected; classification and duplicate-close risk; reopen not demonstrated. | Not verified in PostgreSQL |
| TB, GL, P&L, BS, cash flow, ageing, valuation | Services mapped; no golden runtime reconciliation. | Not verified |
| Precision/repeated transactions | Decimal usage observed; selected explicit 2dp auxiliary mappings; no cumulative test. | Not verified |

## Appendix B — Scope

Discovered solution projects CheckBook.Domain, CheckBook.Application, CheckBook.Infrastructure, CheckBook.API; Flutter client under frontend/checkbook; PostgreSQL EF migrations; and unit/integration suites. Conclusions distinguish source inspection from executed tests. No production source, migration or database was altered. This engineering/accounting logic review is not a statutory audit opinion or GST certification.
