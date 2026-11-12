/*
  cleanup-dev.sql  (DRAFT, NOT RUN)  --  removes the synthetic dev tenant and everything written for it

  Finds the tenant with code SYNDEV (created by seed-dev.sql) and deletes, for that tenant number only, the
  rows in the seeded tables and in every table the registration procedures write (68 tables, found by
  reading the 30 procedures reachable from pInsertRegistrationDetails). Other tenants are never touched:
  every DELETE is filtered by the SYNDEV tenant number (or its TNT string for the two tables that only
  carry the string).

  DRY RUN BY DEFAULT. Always pass the Execute variable on the command line:
      -v Execute=0   count what would be deleted, change nothing
      -v Execute=1   delete, verify, commit
  If the variable is missing sqlcmd stops with an error and nothing runs.

  Run with sqlcmd -I. Target: the local LIMS database on LocalDB only.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'LIMS' OR @@SERVERNAME NOT LIKE N'%LOCALDB%'
    THROW 50001, 'Refusing to run: not the local LIMS database.', 1;

DECLARE @Execute bit = CASE WHEN '$(Execute)' = '1' THEN 1 ELSE 0 END;
IF '$(Execute)' NOT IN ('0', '1')
    THROW 50005, 'Execute must be 0 (dry run) or 1 (delete).', 1;

DECLARE @T int;
IF (SELECT COUNT(*) FROM TenantList WHERE TenantListCODE = N'SYNDEV') > 1
    THROW 50006, 'Refusing to run: more than one SYNDEV tenant exists.', 1;
SELECT @T = TenantListNo FROM TenantList WHERE TenantListCODE = N'SYNDEV';
IF @T IS NULL
BEGIN
    PRINT 'No SYNDEV tenant found: nothing to clean.';
    RETURN;
END
DECLARE @TID varchar(15) = 'TNT' + CAST(@T AS varchar(10));
PRINT 'SYNDEV tenant number = ' + CAST(@T AS varchar(10)) + CASE WHEN @Execute = 1 THEN '  (EXECUTE)' ELSE '  (dry run)' END;

CREATE TABLE #Tables (Name sysname NOT NULL PRIMARY KEY);
INSERT INTO #Tables (Name) VALUES
 (N'TenantBranches'), (N'Users'), (N'Department'), (N'Analyte'), (N'PriceList'), (N'PriceListServices'),
 (N'PatternIDGenerate'), (N'CurrencyTenantMap'),
 (N'AuditTrial'), (N'BarcodePrinter'), (N'BillCancel'), (N'BillCanceldetails'), (N'BillPayments'), (N'Booking'),
 (N'BookingServices'), (N'CreditBillLimit'), (N'DigitalConsent'), (N'DispatchQueue'), (N'DispatchQueueCustom'),
 (N'EligibleTracker'), (N'GracePeriod'), (N'HISIntegrationPushorder_HL7'), (N'HL7Integration'),
 (N'InsuranceRequestLog'), (N'LimsToEmrIntegrationQueue'), (N'LimsToEmrIntegrationSkipLog'), (N'LoyaltyLog'),
 (N'LoyaltyPoints'), (N'ModalityOrder'), (N'NABIDHIntegration'), (N'NotificationIcon'), (N'Orderdetails'),
 (N'OrderList'), (N'OrderResults'), (N'Orders'), (N'OrderSamples'), (N'OrderSet'), (N'OrdersSampleRegistration'),
 (N'OrdersValidate'), (N'PacsIntegration_HL7'), (N'PatternIDDepartmentGenerate'), (N'PRDocumentRequest'),
 (N'PriorRequestSubject'), (N'PriorRequestSubject_History'), (N'RiayatiIntegration'), (N'SignUp'),
 (N'SignUpCommunication'), (N'SinglePageRegistrationChildLogDetails'), (N'SinglePageRegistrationLogDetails'),
 (N'SubClientMaster'), (N'Subject'), (N'Subject_History'), (N'SubjectBill'), (N'SubjectBill_History'),
 (N'SubjectBillDetails'), (N'SubjectBillDetails_History'), (N'SubjectBillInsurance'),
 (N'SubjectBillInsurance_History'), (N'SubjectCommunication'), (N'SubjectCommunication_History'),
 (N'SubjectDiagnosisInfo'), (N'SubjectDues'), (N'SubjectEligibilityStatus'), (N'SubjectEncounter'),
 (N'SubjectEncounter_History'), (N'SubjectEncounterMaternalDetails'), (N'SubjectFamilyRelationship'),
 (N'SubjectInsurance'), (N'SubjectInsurance_History'), (N'SubjectPrivilegeCardMapping'), (N'TaskList'),
 (N'TatReportTransaction'), (N'ZohoIntegrationQueue'), (N'DeptWisePatternIDGenerate');

CREATE TABLE #Plan (Name sysname, FilterColumn sysname NULL, RowsFound int NULL, Note nvarchar(100) NULL);

DECLARE @Name sysname, @Col sysname, @Sql nvarchar(max), @Rows int;
DECLARE c CURSOR LOCAL FAST_FORWARD FOR SELECT Name FROM #Tables ORDER BY Name;
OPEN c;
FETCH NEXT FROM c INTO @Name;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Col = NULL;
    IF OBJECT_ID(QUOTENAME(@Name), 'U') IS NULL
        INSERT INTO #Plan VALUES (@Name, NULL, NULL, 'table not in this database: skipped');
    ELSE
    BEGIN
        IF COL_LENGTH(QUOTENAME(@Name), 'TenantNo') IS NOT NULL SET @Col = N'TenantNo';
        ELSE IF COL_LENGTH(QUOTENAME(@Name), 'TenantID') IS NOT NULL SET @Col = N'TenantID';

        IF @Col IS NULL
            INSERT INTO #Plan VALUES (@Name, NULL, NULL, 'NO tenant column: skipped, review by hand');
        ELSE
        BEGIN
            SET @Sql = N'SELECT @n = COUNT(*) FROM ' + QUOTENAME(@Name) + N' WHERE ' + QUOTENAME(@Col)
                     + CASE WHEN @Col = N'TenantNo' THEN N' = @t' ELSE N' = @tid' END;
            EXEC sp_executesql @Sql, N'@n int OUTPUT, @t int, @tid varchar(15)', @n = @Rows OUTPUT, @t = @T, @tid = @TID;
            INSERT INTO #Plan VALUES (@Name, @Col, @Rows, NULL);
        END
    END
    FETCH NEXT FROM c INTO @Name;
END
CLOSE c; DEALLOCATE c;

PRINT '--- rows belonging to the SYNDEV tenant (tables with none are omitted)';
SELECT Name, FilterColumn, RowsFound FROM #Plan WHERE RowsFound > 0 ORDER BY Name;
PRINT '--- tables skipped';
SELECT Name, Note FROM #Plan WHERE Note IS NOT NULL ORDER BY Name;
SELECT SUM(ISNULL(RowsFound, 0)) + 1 AS TotalRowsIncludingTenantListRow FROM #Plan;

IF @Execute = 0
BEGIN
    PRINT 'Dry run: nothing was deleted. Re-run with -v Execute=1 to delete.';
    RETURN;
END

BEGIN TRY
    BEGIN TRAN;

    DECLARE d CURSOR LOCAL FAST_FORWARD FOR SELECT Name, FilterColumn FROM #Plan WHERE RowsFound > 0;
    OPEN d;
    FETCH NEXT FROM d INTO @Name, @Col;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @Sql = N'DELETE FROM ' + QUOTENAME(@Name) + N' WHERE ' + QUOTENAME(@Col)
                 + CASE WHEN @Col = N'TenantNo' THEN N' = @t' ELSE N' = @tid' END;
        EXEC sp_executesql @Sql, N'@t int, @tid varchar(15)', @t = @T, @tid = @TID;
        FETCH NEXT FROM d INTO @Name, @Col;
    END
    CLOSE d; DEALLOCATE d;

    DELETE FROM TenantList WHERE TenantListNo = @T AND TenantListCODE = N'SYNDEV';

    -- Verify: nothing left for the tenant in any listed table.
    DECLARE @Left int = 0, @Check int;
    DECLARE v CURSOR LOCAL FAST_FORWARD FOR SELECT Name, FilterColumn FROM #Plan WHERE FilterColumn IS NOT NULL;
    OPEN v;
    FETCH NEXT FROM v INTO @Name, @Col;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @Sql = N'SELECT @n = COUNT(*) FROM ' + QUOTENAME(@Name) + N' WHERE ' + QUOTENAME(@Col)
                 + CASE WHEN @Col = N'TenantNo' THEN N' = @t' ELSE N' = @tid' END;
        EXEC sp_executesql @Sql, N'@n int OUTPUT, @t int, @tid varchar(15)', @n = @Check OUTPUT, @t = @T, @tid = @TID;
        SET @Left += @Check;
        FETCH NEXT FROM v INTO @Name, @Col;
    END
    CLOSE v; DEALLOCATE v;
    IF @Left <> 0 OR EXISTS (SELECT 1 FROM TenantList WHERE TenantListCODE = N'SYNDEV')
        THROW 50007, 'Cleanup verification failed; nothing was committed.', 1;

    COMMIT TRAN;
    PRINT 'Deleted and committed. No SYNDEV rows remain.';
END TRY
BEGIN CATCH
    PRINT 'ERROR ' + CAST(ERROR_NUMBER() AS varchar(10)) + ' line ' + CAST(ERROR_LINE() AS varchar(10)) + ': ' + ERROR_MESSAGE();
    IF @@TRANCOUNT > 0 ROLLBACK TRAN;
    PRINT 'ROLLED BACK: nothing was deleted.';
    THROW;
END CATCH
