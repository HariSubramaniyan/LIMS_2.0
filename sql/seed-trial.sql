/*
  seed-trial.sql  (DRAFT, NOT RUN)

  One transaction that ALWAYS rolls back. It seeds synthetic master rows, calls the read-only duplicate and
  pricing procedures, calls pInsertRegistrationDetails with synthetic data, prints what came back and what
  was written, then rolls everything back. It creates no table, column, schema or database.

  Target: the local LIMS database on (localdb)\MSSQLLocalDB only. The guards below stop the script on any
  other server or database, or if the database already contains patients.

  Run protocol and success criteria: docs/seed-plan.md
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

-- Guards ---------------------------------------------------------------------------------------------
IF DB_NAME() <> N'LIMS' OR @@SERVERNAME NOT LIKE N'%LOCALDB%'
    THROW 50001, 'Refusing to run: not the local LIMS database.', 1;
IF EXISTS (SELECT 1 FROM Subject)
    THROW 50002, 'Refusing to run: Subject already contains rows.', 1;
PRINT 'guards passed: ' + @@SERVERNAME + ' / ' + DB_NAME();

DECLARE @Today datetime = GETDATE();
DECLARE @T int, @B int, @U int, @D int, @A int, @PL int;
DECLARE @TID varchar(15), @BID varchar(15), @AnalyteID varchar(15), @PLID varchar(15);
DECLARE @Subject nvarchar(max), @Billing nvarchar(max);

BEGIN TRY
    BEGIN TRAN;

    -- Seed: tenant, branch, user ---------------------------------------------------------------------
    INSERT INTO TenantList (TenantListCODE, TenantListName, TenantDisplayText, Status, CreatedOn, CreatedBy)
    VALUES (N'SYN', N'Synthetic Tenant', N'Synthetic Tenant', 1, @Today, N'SEED');
    SET @T = SCOPE_IDENTITY();
    SET @TID = 'TNT' + CAST(@T AS varchar(10));

    INSERT INTO TenantBranches (TenantBranchesCode, TenantBranchesName, BranchDisplayText, TimeZone, TenantID,
                                Status, CreatedOn, CreatedBy, TenantNo, IsProcessing, IsLive)
    VALUES (N'SYNB', N'Synthetic Branch', N'Synthetic Branch', N'+05:30', @TID, 1, @Today, N'SEED', @T, 1, 1);
    SET @B = SCOPE_IDENTITY();
    SET @BID = 'TNB' + CAST(@B AS varchar(10));

    INSERT INTO Users (UsersName, IsActive, TenantID, TenantBranchID, TenantNo, TenantBranchNo, Status, CreateOn, Createdby)
    VALUES (N'Synthetic User', 1, @TID, @BID, @T, @B, 1, @Today, N'SEED');
    SET @U = SCOPE_IDENTITY();

    -- Seed: department, one orderable analyte --------------------------------------------------------
    INSERT INTO Department (DepartmentCode, DepartmentName, DeptDisplayText, TenantID, TenantBranchID, TenantNo, TenantBranchNo, Status, CreatedOn, CreatedBy)
    VALUES (N'SYNDEP', N'Synthetic Department', N'Synthetic Department', @TID, @BID, @T, @B, 1, @Today, N'SEED');
    SET @D = SCOPE_IDENTITY();

    INSERT INTO Analyte (AnalyteCODE, AnalyteName, AnalyteDisplayText, AnalyteDeptID, DepartmentNo, AnalyteISOrderable,
                         IsActive, Status, Isdiscountable, IsQuantityChange, IsAmountEditable, IsCritical, ReleaseHours,
                         TenantID, TenantBranchID, TenantNo, TenantBranchNo, CreatedOn, CreatedBy)
    SELECT N'SYNA1', N'Synthetic Analyte', N'Synthetic Analyte', DepartmentID, @D, 1,
           1, 1, 1, 0, 0, 0, 0,
           @TID, @BID, @T, @B, @Today, N'SEED'
    FROM Department WHERE DepartmentNo = @D;
    SET @A = SCOPE_IDENTITY();
    SELECT @AnalyteID = AnalyteID FROM Analyte WHERE AnalyteNo = @A;

    -- Seed: default price list with one price --------------------------------------------------------
    INSERT INTO PriceList (PriceListCode, PriceListName, IsDefaultPriceList, EffectiveFrom, EffectiveTo, TenantID,
                           TenantBranchID, STATUS, CreatedOn, CreatedBy, TenantNo, TenantbranchNo, PricelistType)
    VALUES (N'SYNPL', N'Synthetic Price List', 1, DATEADD(year, -1, @Today), DATEADD(year, 1, @Today), @TID,
            @BID, 1, @Today, N'SEED', @T, @B, N'Blng');
    SET @PL = SCOPE_IDENTITY();
    SELECT @PLID = PriceListID FROM PriceList WHERE PriceListNo = @PL;

    INSERT INTO PriceListServices (ServiceID, ServiceTypeCode, PriceListID, Amount, TenantID, TenantBranchID, STATUS,
                                   CreatedOn, CreatedBy, ServiceNo, TenantNo, TenantbranchNo, PriceListNo)
    VALUES (@AnalyteID, N'ANA', @PLID, 100.00, @TID, @BID, 1, @Today, N'SEED', @A, @T, @B, @PL);

    -- Seed: ID counters (synthetic patterns) ---------------------------------------------------------
    INSERT INTO PatternIDGenerate (Preffix, Separator, Suffix, Increament_By, IncrVal, PatternType, TenantID,
                                   TenantBranchID, PatternLength, IsVisitdateprefix, IsReset, Createdon, Modifiedon)
    VALUES (N'SP', N'-', 0, 1, 0, N'PAT', @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'SV', N'-', 0, 1, 0, N'VST', @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'ST', N'-', 0, 1, 0, N'TK',  @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'SB', N'-', 0, 1, 0, N'BLL', @TID, @BID, 6, 0, 0, @Today, @Today);

    -- Seed: currency map -----------------------------------------------------------------------------
    INSERT INTO CurrencyTenantMap (CurrencyID, IsDefaultCurrency, TenantID, TenantBranchID, STATUS, CreatedOn, CreatedBy)
    VALUES (N'INR', 1, @TID, @BID, 1, @Today, N'SEED');

    PRINT 'seeded: tenant=' + CAST(@T AS varchar(10)) + ' branch=' + CAST(@B AS varchar(10)) + ' user=' + CAST(@U AS varchar(10))
        + ' analyte=' + CAST(@A AS varchar(10)) + ' pricelist=' + CAST(@PL AS varchar(10));

    -- Trial 1: duplicate check (read-only procedure), expect 0 ---------------------------------------
    PRINT '--- pGetURNIDValidation_101 (expect 0)';
    EXEC pGetURNIDValidation_101 @URNIDType = N'SYN', @URNID = N'SYN-TRIAL-0001', @TenantBranchID = @BID,
         @TenantID = @TID, @SubjectNo = 0;

    -- Trial 2: pricing (read-only procedure), expect one row -----------------------------------------
    PRINT '--- pGetRegistrationServiceDetails (expect one row, rate 100)';
    EXEC pGetRegistrationServiceDetails @RefferralType = NULL, @ServiceType = N'ANA', @PaymentType = N'Cash',
         @CustomerNo = NULL, @DoctorNo = NULL, @ServiceNo = @A, @TenantNo = @T, @TenantBranchNo = @B,
         @PriceId = NULL, @PriceNo = NULL;

    -- Trial 3: registration, same payload shape the Step 6 JSON builder produces -----------------------
    SET @Subject = N'{"Demographics":{"Title":"Mr","FirstName":"Test","LastName":"Patient","Gender":"Male","DOB":"19900101"},'
        + N'"Identification":{"URNIDType":"SYN","URNID":"SYN-TRIAL-0001"},'
        + N'"Communication":{"Mobile":"5550100"},"Referral":{},"EncounterType":"OP"}';
    SET @Billing = CONCAT(
        N'{"DiscountEntity":{"DiscountAmountRPercentage":"0","DiscountFlag":"A"},',
        N'"GrossDetails":{"GrossAmount":100,"DiscountAmount":0,"NetAmount":100,"RoundOff":0,"CollectedAmount":100,"DueAmount":0,"PaymentType":"Cash"},',
        N'"PaymentEntity":[{"Amount":100,"PaymentMode":"Cash"}],',
        N'"ServiceEntity":[{"Amount":100,"ServiceAmount":100,"ServiceDiscount":"0","DiscountType":"A","NetAmount":100,',
        N'"ServiceID":"', @AnalyteID, N'","ServiceCode":"SYNA1","ServiceName":"Synthetic Analyte","ServiceNo":', @A,
        N',"ServiceType":"ANA","ServiceQuantity":1,"IsallowzeroBilling":false,"IsQuantityChange":false,"IsOutsource":false,',
        N'"IsNewBornScreening":false,"IsMaternalInfo":false,"IsFreeService":false,"IsDiscountable":true,"IsAmountEditable":false,',
        N'"HasComponents":false,"IsAuthReq":false,"DepartmentNo":', @D, N',"DepartmentName":"Synthetic Department","STAT":false,',
        N'"IsNonInsurance":false,"OrdersNo":0,"SubjectBillDetailsNo":0,"PriceListNo":', @PL, N',"PriceListID":"', @PLID,
        N'","IsPriceListSelected":false}]}');

    PRINT '--- pInsertRegistrationDetails (result sets follow)';
    EXEC pInsertRegistrationDetails @TenantNo = @T, @TenantBranchNo = @B, @UserNo = @U,
         @SubjectEntity = @Subject, @BillingEntity = @Billing;

    -- Inside the transaction: what the call wrote ----------------------------------------------------
    PRINT '--- rows written inside the transaction';
    SELECT 'Subject' AS tbl, COUNT(*) AS n FROM Subject UNION ALL
    SELECT 'SubjectEncounter', COUNT(*) FROM SubjectEncounter UNION ALL
    SELECT 'SubjectBill', COUNT(*) FROM SubjectBill UNION ALL
    SELECT 'SubjectBillDetails', COUNT(*) FROM SubjectBillDetails UNION ALL
    SELECT 'BillPayments', COUNT(*) FROM BillPayments UNION ALL
    SELECT 'SubjectDues', COUNT(*) FROM SubjectDues UNION ALL
    SELECT 'OrderSet', COUNT(*) FROM OrderSet UNION ALL
    SELECT 'Orders', COUNT(*) FROM Orders UNION ALL
    SELECT 'Orderlist', COUNT(*) FROM Orderlist UNION ALL
    SELECT 'BarcodePrinter', COUNT(*) FROM BarcodePrinter UNION ALL
    SELECT 'AuditTrial', COUNT(*) FROM AuditTrial;
    SELECT SubjectID, FirstName, LastName, PrimaryID, TenantNo, TenantbranchNo FROM Subject;
    SELECT SubjectEncounterNo, SubjectEncounterID, SubjectID, EncounterType, EncounterStatus FROM SubjectEncounter;
    SELECT SubjectBillNo, BillNo, GrossAmount, NetAmount, IsDue FROM SubjectBill;
    SELECT PatternType, IncrVal FROM PatternIDGenerate ORDER BY PatternType;

    ROLLBACK TRAN;
    PRINT 'ROLLED BACK (normal end)';
END TRY
BEGIN CATCH
    PRINT 'ERROR ' + CAST(ERROR_NUMBER() AS varchar(10)) + ' in ' + ISNULL(ERROR_PROCEDURE(), N'(script)')
        + ' line ' + CAST(ERROR_LINE() AS varchar(10)) + ': ' + ERROR_MESSAGE();
    IF @@TRANCOUNT > 0 ROLLBACK TRAN;
    PRINT 'ROLLED BACK (after error)';
END CATCH

-- After rollback: every count must be 0 --------------------------------------------------------------
PRINT '--- counts after rollback (all must be 0)';
SELECT 'TenantList' AS tbl, COUNT(*) AS n FROM TenantList UNION ALL
SELECT 'TenantBranches', COUNT(*) FROM TenantBranches UNION ALL
SELECT 'Users', COUNT(*) FROM Users UNION ALL
SELECT 'Department', COUNT(*) FROM Department UNION ALL
SELECT 'Analyte', COUNT(*) FROM Analyte UNION ALL
SELECT 'PriceList', COUNT(*) FROM PriceList UNION ALL
SELECT 'PriceListServices', COUNT(*) FROM PriceListServices UNION ALL
SELECT 'PatternIDGenerate', COUNT(*) FROM PatternIDGenerate UNION ALL
SELECT 'CurrencyTenantMap', COUNT(*) FROM CurrencyTenantMap UNION ALL
SELECT 'Subject', COUNT(*) FROM Subject UNION ALL
SELECT 'SubjectEncounter', COUNT(*) FROM SubjectEncounter UNION ALL
SELECT 'SubjectBill', COUNT(*) FROM SubjectBill UNION ALL
SELECT 'Orders', COUNT(*) FROM Orders UNION ALL
SELECT 'BarcodePrinter', COUNT(*) FROM BarcodePrinter UNION ALL
SELECT 'AuditTrial', COUNT(*) FROM AuditTrial;
