/*
  seed-dev.sql  (DRAFT, NOT RUN)  --  COMMITS synthetic master data

  Purpose: let the registration service and page be tried against the local LIMS database. Unlike
  seed-trial.sql this script COMMITS. It inserts one clearly synthetic tenant ("SYNDEV") with one branch, one
  user, one department, three analytes, one default price list with three prices, ID counters and a currency
  row. It creates no table, column, schema or database. Remove everything again with cleanup-dev.sql.

  Run with sqlcmd -I (QUOTED_IDENTIFIER must be on). Target: the local LIMS database on LocalDB only.
  The guards below stop the script on any other server or database, if Subject already has rows, or if the
  synthetic tenant already exists (so it can never be applied twice).

  Every synthetic row carries CreatedBy = 'SYNDEV' or belongs to the SYNDEV tenant.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'LIMS' OR @@SERVERNAME NOT LIKE N'%LOCALDB%'
    THROW 50001, 'Refusing to run: not the local LIMS database.', 1;
IF EXISTS (SELECT 1 FROM Subject)
    THROW 50002, 'Refusing to run: Subject already contains rows.', 1;
IF EXISTS (SELECT 1 FROM TenantList WHERE TenantListCODE = N'SYNDEV')
    THROW 50003, 'Refusing to run: the synthetic tenant SYNDEV already exists. Run cleanup-dev.sql first.', 1;
PRINT 'guards passed: ' + @@SERVERNAME + ' / ' + DB_NAME();

DECLARE @Today datetime = GETDATE();
DECLARE @T int, @B int, @U int, @D int, @PL int;
DECLARE @TID varchar(15), @BID varchar(15), @PLID varchar(15);

BEGIN TRY
    BEGIN TRAN;

    INSERT INTO TenantList (TenantListCODE, TenantListName, TenantDisplayText, Status, CreatedOn, CreatedBy)
    VALUES (N'SYNDEV', N'Synthetic Dev Tenant', N'Synthetic Dev Tenant', 1, @Today, N'SYNDEV');
    SET @T = SCOPE_IDENTITY();
    SET @TID = 'TNT' + CAST(@T AS varchar(10));

    INSERT INTO TenantBranches (TenantBranchesCode, TenantBranchesName, BranchDisplayText, TimeZone, TenantID,
                                Status, CreatedOn, CreatedBy, TenantNo, IsProcessing, IsLive)
    VALUES (N'SYNDEVB', N'Synthetic Dev Branch', N'Synthetic Dev Branch', N'+05:30', @TID, 1, @Today, N'SYNDEV', @T, 1, 1);
    SET @B = SCOPE_IDENTITY();
    SET @BID = 'TNB' + CAST(@B AS varchar(10));

    INSERT INTO Users (UsersName, IsActive, TenantID, TenantBranchID, TenantNo, TenantBranchNo, Status, CreateOn, Createdby)
    VALUES (N'Synthetic Dev User', 1, @TID, @BID, @T, @B, 1, @Today, N'SYNDEV');
    SET @U = SCOPE_IDENTITY();

    INSERT INTO Department (DepartmentCode, DepartmentName, DeptDisplayText, TenantID, TenantBranchID, TenantNo,
                            TenantBranchNo, Status, CreatedOn, CreatedBy)
    VALUES (N'SYNDEP', N'Synthetic Department', N'Synthetic Department', @TID, @BID, @T, @B, 1, @Today, N'SYNDEV');
    SET @D = SCOPE_IDENTITY();

    INSERT INTO Analyte (AnalyteCODE, AnalyteName, AnalyteDisplayText, AnalyteDeptID, DepartmentNo, AnalyteISOrderable,
                         IsActive, Status, Isdiscountable, IsQuantityChange, IsAmountEditable, IsCritical, ReleaseHours,
                         TenantID, TenantBranchID, TenantNo, TenantBranchNo, CreatedOn, CreatedBy)
    SELECT v.Code, v.Name, v.Name, d.DepartmentID, @D, 1,
           1, 1, 1, 0, 0, 0, 0,
           @TID, @BID, @T, @B, @Today, N'SYNDEV'
    FROM Department d
    CROSS JOIN (VALUES (N'SYNA1', N'Synthetic Glucose Test'),
                       (N'SYNA2', N'Synthetic Lipid Test'),
                       (N'SYNA3', N'Synthetic Hemoglobin Test')) AS v(Code, Name)
    WHERE d.DepartmentNo = @D;

    INSERT INTO PriceList (PriceListCode, PriceListName, IsDefaultPriceList, EffectiveFrom, EffectiveTo, TenantID,
                           TenantBranchID, STATUS, CreatedOn, CreatedBy, TenantNo, TenantbranchNo, PricelistType)
    VALUES (N'SYNDEVPL', N'Synthetic Dev Price List', 1, DATEADD(year, -1, @Today), DATEADD(year, 5, @Today), @TID,
            @BID, 1, @Today, N'SYNDEV', @T, @B, N'Blng');
    SET @PL = SCOPE_IDENTITY();
    SELECT @PLID = PriceListID FROM PriceList WHERE PriceListNo = @PL;

    INSERT INTO PriceListServices (ServiceID, ServiceTypeCode, PriceListID, Amount, TenantID, TenantBranchID, STATUS,
                                   CreatedOn, CreatedBy, ServiceNo, TenantNo, TenantbranchNo, PriceListNo)
    SELECT a.AnalyteID, N'ANA', @PLID, p.Amount, @TID, @BID, 1, @Today, N'SYNDEV', a.AnalyteNo, @T, @B, @PL
    FROM Analyte a
    JOIN (VALUES (N'SYNA1', 100.00), (N'SYNA2', 250.00), (N'SYNA3', 75.50)) AS p(Code, Amount) ON p.Code = a.AnalyteCODE
    WHERE a.TenantNo = @T;

    INSERT INTO PatternIDGenerate (Preffix, Separator, Suffix, Increament_By, IncrVal, PatternType, TenantID,
                                   TenantBranchID, PatternLength, IsVisitdateprefix, IsReset, Createdon, Modifiedon)
    VALUES (N'SP', N'-', 0, 1, 0, N'PAT', @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'SV', N'-', 0, 1, 0, N'VST', @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'ST', N'-', 0, 1, 0, N'TK',  @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'SB', N'-', 0, 1, 0, N'BLL', @TID, @BID, 6, 0, 0, @Today, @Today);

    INSERT INTO CurrencyTenantMap (CurrencyID, IsDefaultCurrency, TenantID, TenantBranchID, STATUS, CreatedOn, CreatedBy)
    VALUES (N'INR', 1, @TID, @BID, 1, @Today, N'SYNDEV');

    -- Verify before committing: exactly what was planned.
    IF (SELECT COUNT(*) FROM Analyte WHERE TenantNo = @T) <> 3
       OR (SELECT COUNT(*) FROM PriceListServices WHERE TenantNo = @T) <> 3
       OR (SELECT COUNT(*) FROM PatternIDGenerate WHERE TenantID = @TID) <> 4
        THROW 50004, 'Seed verification failed; nothing was committed.', 1;

    COMMIT TRAN;
END TRY
BEGIN CATCH
    PRINT 'ERROR ' + CAST(ERROR_NUMBER() AS varchar(10)) + ' in ' + ISNULL(ERROR_PROCEDURE(), N'(script)')
        + ' line ' + CAST(ERROR_LINE() AS varchar(10)) + ': ' + ERROR_MESSAGE();
    IF @@TRANCOUNT > 0 ROLLBACK TRAN;
    PRINT 'ROLLED BACK: nothing was committed.';
    THROW;
END CATCH

PRINT '--- committed. Use these numbers for the development token:';
SELECT @T AS TenantNo, @B AS BranchNo, @U AS UserNo;
PRINT '--- synthetic services (search for "Synthetic"):';
SELECT a.AnalyteNo AS ServiceNo, a.AnalyteCODE AS Code, a.AnalyteName AS Name, s.Amount AS Price
FROM Analyte a JOIN PriceListServices s ON s.ServiceNo = a.AnalyteNo AND s.TenantNo = a.TenantNo
WHERE a.TenantNo = @T ORDER BY a.AnalyteNo;
