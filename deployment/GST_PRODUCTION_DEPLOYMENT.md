# GST PRODUCTION DEPLOYMENT CHECKLIST

## A. Pre-Deployment Backup
1. **Full PostgreSQL pg_dump backup:** Run pg_dump -U postgres -F c -d checkbook_db > checkbook_backup.dump
2. **Verify Backup:** Check that checkbook_backup.dump exists and has a non-zero file size.
3. **Restore Verification (MANDATORY):** Restore the backup to a staging environment and verify data integrity before continuing.

## B. Database Migration (Phase 1)
**CRITICAL: Migration MUST happen before Backfill because the migration creates the StateCode column.**
4. **Pause Application Traffic:** Ensure users cannot create new invoices while the data fix is running.
5. **Apply EF Migration:** Execute dotnet ef database update. This safely adds the StateCode columns to Companies and Parties with a default "".

## C. StateCode Data Fix (Phase 2)
**IMPORTANT DISTINCTION:** The SQL audit reports *historical* GST trading behavior for migration readiness. The C# runtime validation operates dynamically on the *incoming* future invoice DTO. A Party lacking historical GST invoices may still require a StateCode if they create a new GST invoice tomorrow.

6. **Run StateCode Audit:** Execute deployment/StateCodeAudit.sql against the production database to identify the scope of missing/invalid StateCodes.
7. **Execute Backfill Script:** Run deployment/BackfillGSTStateCodes.sql. This uses structural GSTIN validation to safely backfill missing StateCodes for all Companies and active Parties possessing a valid GSTIN.
8. **Review Preview Tables:** The backfill script leaves the transaction OPEN (BEGIN;). Review the preview rows.
9. **Commit or Rollback:** Run COMMIT; only if satisfied, otherwise ROLLBACK;.
10. **Resolve Manual Anomalies:** For any records that were reported as WARNING: Unresolved Historical GST Parties or WARNING: Unresolved Companies, the business admin MUST manually supply the correct 2-digit codes.
11. **Final Re-Audit:** Run deployment/StateCodeAudit.sql again. The UnresolvedHistoricalGST count MUST strictly be 0. 

## D. Application Deployment
12. **Deploy Application Binaries:** Swap the application container / release slot to the new GST-enabled build and resume traffic.
13. **Verify AccountSeedService:** The application startup will automatically execute the idempotency-safe account seeder. Check application startup logs to verify AST007-009 and LIA005-007 GST accounts were created without errors.

## E. Smoke Testing
14. **Smoke Test 1:** Open a historical legacy invoice. Ensure it renders correctly.
15. **Smoke Test 2:** Create a Sales Invoice (Intra-state) and verify CGST/SGST ledger balances.
16. **Smoke Test 3:** Create a Sales Invoice (Inter-state) and verify IGST ledger balances.
17. **Smoke Test 4:** Cancel the test invoice and verify exact Journal reversal and Inventory restoration.
