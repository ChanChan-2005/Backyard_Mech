using Backyard_Mech.Models;
using Backyard_Mech.Services;
using Microsoft.EntityFrameworkCore;

namespace Backyard_Mech.Data
{
    public static class DatabaseSeeder
    {
        public static async Task SeedAsync(ApplicationDbContext dbContext, IConfiguration configuration)
        {
            await dbContext.Database.EnsureCreatedAsync();
            await EnsureBusinessSchemaAsync(dbContext);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH(N'dbo.TaxRate', N'ProvinceCode') IS NULL
                    ALTER TABLE dbo.TaxRate ADD ProvinceCode nvarchar(2) NOT NULL CONSTRAINT DF_TaxRate_ProvinceCode DEFAULT (N'NL') WITH VALUES;
                IF COL_LENGTH(N'dbo.TaxRate', N'TaxName') IS NULL ALTER TABLE dbo.TaxRate ADD TaxName nvarchar(160) NULL;
                IF COL_LENGTH(N'dbo.EstimateRevision', N'AppliedTaxRate') IS NULL ALTER TABLE dbo.EstimateRevision ADD AppliedTaxRate decimal(6,4) NULL;
                IF COL_LENGTH(N'dbo.Invoice', N'AppliedTaxRateId') IS NULL ALTER TABLE dbo.Invoice ADD AppliedTaxRateId int NULL;
                IF COL_LENGTH(N'dbo.Invoice', N'AppliedTaxName') IS NULL ALTER TABLE dbo.Invoice ADD AppliedTaxName nvarchar(160) NULL;
                IF COL_LENGTH(N'dbo.Invoice', N'AppliedTaxRate') IS NULL ALTER TABLE dbo.Invoice ADD AppliedTaxRate decimal(6,4) NULL;
                IF COL_LENGTH(N'dbo.Invoice', N'TaxableAmount') IS NULL ALTER TABLE dbo.Invoice ADD TaxableAmount decimal(18,2) NULL;
                IF COL_LENGTH(N'dbo.Invoice', N'DiscountAmount') IS NULL ALTER TABLE dbo.Invoice ADD DiscountAmount decimal(18,2) NOT NULL CONSTRAINT DF_Invoice_DiscountAmount DEFAULT (0) WITH VALUES;
                IF COL_LENGTH(N'dbo.Invoice', N'TotalAmount') IS NULL ALTER TABLE dbo.Invoice ADD TotalAmount decimal(18,2) NULL;
                IF COL_LENGTH(N'dbo.InvoiceAdjustment', N'TaxAmount') IS NULL ALTER TABLE dbo.InvoiceAdjustment ADD TaxAmount decimal(18,2) NULL;
                IF COL_LENGTH(N'dbo.InvoiceAdjustment', N'NetAmount') IS NULL ALTER TABLE dbo.InvoiceAdjustment ADD NetAmount decimal(18,2) NULL;
                IF OBJECT_ID(N'dbo.GarageSettings', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.GarageSettings', N'GstHstRegistrationConfirmed') IS NULL
                    ALTER TABLE dbo.GarageSettings ADD GstHstRegistrationConfirmed bit NOT NULL CONSTRAINT DF_GarageSettings_GstHstRegistrationConfirmed DEFAULT (0) WITH VALUES;
                """);
            // SQL Server resolves column references at batch compilation, before ALTER TABLE runs.
            await dbContext.Database.ExecuteSqlRawAsync("""
                UPDATE dbo.TaxRate SET TaxName = CASE WHEN Description LIKE N'%Harmonized Sales Tax%' OR Description IS NULL THEN N'HST' ELSE Description END
                WHERE TaxName IS NULL;
                UPDATE i SET AppliedTaxRateId = i.TaxRateId, AppliedTaxName = COALESCE(t.TaxName,t.Description),
                    AppliedTaxRate = CASE WHEN i.Subtotal > 0 AND i.TaxAmount BETWEEN 0 AND i.Subtotal
                        THEN ROUND(i.TaxAmount / i.Subtotal, 4) ELSE t.Rate END,
                    TaxableAmount = i.Subtotal, TotalAmount = COALESCE(i.Subtotal,0) + COALESCE(i.TaxAmount,0)
                FROM dbo.Invoice i LEFT JOIN dbo.TaxRate t ON t.TaxRateId = i.TaxRateId
                WHERE i.AppliedTaxRate IS NULL;
                UPDATE a SET TaxAmount = ROUND(a.Amount * COALESCE(i.AppliedTaxRate,0) / (1 + COALESCE(i.AppliedTaxRate,0)), 2),
                    NetAmount = a.Amount - ROUND(a.Amount * COALESCE(i.AppliedTaxRate,0) / (1 + COALESCE(i.AppliedTaxRate,0)), 2)
                FROM dbo.InvoiceAdjustment a JOIN dbo.Invoice i ON i.InvoiceId = a.InvoiceId
                WHERE a.TaxAmount IS NULL AND a.Amount IS NOT NULL;
                UPDATE r SET AppliedTaxRate = t.Rate FROM dbo.EstimateRevision r
                CROSS APPLY (SELECT TOP (1) Rate FROM dbo.TaxRate WHERE ProvinceCode = N'NL'
                    AND (EffectiveFrom IS NULL OR EffectiveFrom <= r.CreatedUtc)
                    AND (EffectiveTo IS NULL OR EffectiveTo >= r.CreatedUtc) ORDER BY EffectiveFrom DESC) t
                WHERE r.AppliedTaxRate IS NULL AND r.Subtotal > 0 AND r.TaxAmount > 0
                    AND ROUND(r.Subtotal * t.Rate, 2) = r.TaxAmount;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.StripeCheckoutAttempt', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.StripeCheckoutAttempt (
                        StripeCheckoutAttemptId int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        InvoiceId int NOT NULL,
                        SessionId nvarchar(255) NULL,
                        AmountCents bigint NOT NULL,
                        Status nvarchar(20) NOT NULL,
                        CreatedUtc datetime2 NOT NULL,
                        ExpiresUtc datetime2 NULL,
                        IsPos bit NOT NULL CONSTRAINT DF_StripeCheckoutAttempt_IsPos DEFAULT (0)
                    );
                    CREATE UNIQUE INDEX UX_StripeCheckoutAttempt_SessionId ON dbo.StripeCheckoutAttempt(SessionId) WHERE SessionId IS NOT NULL;
                    CREATE UNIQUE INDEX UX_StripeCheckoutAttempt_PendingInvoice ON dbo.StripeCheckoutAttempt(InvoiceId) WHERE Status = N'Pending';
                END;
                IF OBJECT_ID(N'dbo.StripeCheckoutAttempt', N'U') IS NOT NULL
                    AND COL_LENGTH(N'dbo.StripeCheckoutAttempt', N'IsPos') IS NULL
                    ALTER TABLE dbo.StripeCheckoutAttempt ADD IsPos bit NOT NULL CONSTRAINT DF_StripeCheckoutAttempt_IsPos DEFAULT (0) WITH VALUES;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH(N'dbo.Payment', N'AmountTendered') IS NULL ALTER TABLE dbo.Payment ADD AmountTendered decimal(18,2) NULL;
                IF COL_LENGTH(N'dbo.Payment', N'ChangeGiven') IS NULL ALTER TABLE dbo.Payment ADD ChangeGiven decimal(18,2) NULL;
                IF COL_LENGTH(N'dbo.Payment', N'ReceiptNumber') IS NULL ALTER TABLE dbo.Payment ADD ReceiptNumber nvarchar(160) NULL;
                EXEC(N'UPDATE dbo.Payment SET ReceiptNumber = CONCAT(N''RCP-'', PaymentId) WHERE ReceiptNumber IS NULL AND Amount > 0;');
                """);
            await EnsureVehicleValidationSchemaAsync(dbContext);
            await EnsureWorkOrderRatingsSchemaAsync(dbContext);
            await BackfillLegacyCustomerAddressesAsync(dbContext);
            await dbContext.Database.ExecuteSqlRawAsync("IF NOT EXISTS (SELECT 1 FROM dbo.TaxRate) INSERT INTO dbo.TaxRate (TaxName, Description, ProvinceCode, Rate, EffectiveFrom, EffectiveTo) VALUES (N'HST', N'HST', N'NL', 0.15, '2016-07-01T00:00:00', NULL);");
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.InvoiceNumberCounter', N'U') IS NOT NULL
                   AND NOT EXISTS (SELECT 1 FROM dbo.InvoiceNumberCounter WHERE InvoiceNumberCounterId = 1)
                BEGIN
                    IF COLUMNPROPERTY(OBJECT_ID(N'dbo.InvoiceNumberCounter'), 'InvoiceNumberCounterId', 'IsIdentity') = 1
                        EXEC(N'SET IDENTITY_INSERT dbo.InvoiceNumberCounter ON; INSERT dbo.InvoiceNumberCounter (InvoiceNumberCounterId, Prefix, LastNumber) VALUES (1, N''INV-'', 0); SET IDENTITY_INSERT dbo.InvoiceNumberCounter OFF;');
                    ELSE
                        INSERT dbo.InvoiceNumberCounter (InvoiceNumberCounterId, Prefix, LastNumber) VALUES (1, N'INV-', 0);
                END;
                """);
            await PartCategoryCatalogSeed.EnsureAsync(dbContext);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH('dbo.Supplier', 'UnitNumber') IS NULL ALTER TABLE dbo.Supplier ADD UnitNumber nvarchar(20) NULL;
                IF COL_LENGTH('dbo.Supplier', 'StreetNumber') IS NULL ALTER TABLE dbo.Supplier ADD StreetNumber nvarchar(20) NULL;
                IF COL_LENGTH('dbo.Supplier', 'StreetName') IS NULL ALTER TABLE dbo.Supplier ADD StreetName nvarchar(150) NULL;
                IF COL_LENGTH('dbo.Supplier', 'StreetType') IS NULL ALTER TABLE dbo.Supplier ADD StreetType nvarchar(30) NULL;
                """);
            await SecuritySchema.EnsureAsync(dbContext);
            await StaffAccessSeed.EnsureAsync(dbContext);
            await RootAdministratorSeed.EnsureAsync(dbContext, configuration);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.GarageSettings', N'U') IS NULL
                    CREATE TABLE dbo.GarageSettings (
                        Id int NOT NULL PRIMARY KEY,
                        ValuesJson nvarchar(max) NOT NULL,
                        Logo varbinary(max) NULL,
                        LogoContentType nvarchar(30) NULL,
                        Revision uniqueidentifier NOT NULL,
                        GstHstRegistrationConfirmed bit NOT NULL CONSTRAINT DF_GarageSettings_GstHstRegistrationConfirmed DEFAULT (0)
                    );
                IF NOT EXISTS (SELECT 1 FROM dbo.GarageSettings WHERE Id = 1)
                    INSERT dbo.GarageSettings (Id, ValuesJson, Revision, GstHstRegistrationConfirmed)
                    VALUES (1, N'{{}}', NEWID(), 0);
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.EmailDelivery', N'U') IS NULL
                    CREATE TABLE dbo.EmailDelivery (
                        DeliveryKey nvarchar(200) NOT NULL PRIMARY KEY,
                        Kind nvarchar(40) NOT NULL,
                        Recipient nvarchar(256) NOT NULL,
                        Status nvarchar(16) NOT NULL,
                        AttemptCount int NOT NULL,
                        CreatedUtc datetime2 NOT NULL,
                        NextAttemptUtc datetime2 NULL,
                        LeaseUntilUtc datetime2 NULL,
                        SentUtc datetime2 NULL,
                        LastError nvarchar(100) NULL
                    );
                """);


            if (await dbContext.Users.AnyAsync())
            {
                return;
            }

            var seedSection = configuration.GetSection("SeedAdminUser");
            var email = seedSection["Email"] ?? "admin123";
            var userName = seedSection["UserName"] ?? "Admin";
            var password = seedSection["Password"]
                ?? throw new InvalidOperationException("Seed admin password is required. Set SeedAdminUser__Password in configuration.");
            var role = "RootAdmin";

            dbContext.Users.Add(new AppUser
            {
                Email = email,
                UserName = userName,
                PasswordHash = PasswordHasher.Hash(password),
                Role = role,
                IsActive = true
            });

            await dbContext.SaveChangesAsync();
        }

        private static async Task EnsureBusinessSchemaAsync(ApplicationDbContext dbContext)
        {
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.Users', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.Users', N'IsBlocked') IS NULL ALTER TABLE dbo.Users ADD IsBlocked BIT NOT NULL CONSTRAINT DF_Users_IsBlocked DEFAULT (0);");
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.Customer', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.Customer', N'UnitNumber') IS NULL ALTER TABLE dbo.Customer ADD UnitNumber nvarchar(20) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'StreetNumber') IS NULL ALTER TABLE dbo.Customer ADD StreetNumber nvarchar(20) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'StreetName') IS NULL ALTER TABLE dbo.Customer ADD StreetName nvarchar(150) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'StreetType') IS NULL ALTER TABLE dbo.Customer ADD StreetType nvarchar(30) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'StreetDirection') IS NULL ALTER TABLE dbo.Customer ADD StreetDirection nvarchar(2) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'CountryCode') IS NULL ALTER TABLE dbo.Customer ADD CountryCode nvarchar(2) NOT NULL CONSTRAINT DF_Customer_CountryCode DEFAULT (N'CA') WITH VALUES;
                END;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.Customer', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.Customer', N'FirstName') > 200 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(FirstName) > 100) ALTER TABLE dbo.Customer ALTER COLUMN FirstName nvarchar(100) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'LastName') > 200 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(LastName) > 100) ALTER TABLE dbo.Customer ALTER COLUMN LastName nvarchar(100) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'Email') > 508 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(Email) > 254) ALTER TABLE dbo.Customer ALTER COLUMN Email nvarchar(254) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'Phone') > 40 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(Phone) > 20) ALTER TABLE dbo.Customer ALTER COLUMN Phone nvarchar(20) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'StreetName') > 200 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(StreetName) > 100) ALTER TABLE dbo.Customer ALTER COLUMN StreetName nvarchar(100) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'City') > 200 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(City) > 100) ALTER TABLE dbo.Customer ALTER COLUMN City nvarchar(100) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'Province') > 4 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(Province) > 2) ALTER TABLE dbo.Customer ALTER COLUMN Province nvarchar(2) NULL;
                    IF COL_LENGTH(N'dbo.Customer', N'PostalCode') > 14 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(PostalCode) > 7) ALTER TABLE dbo.Customer ALTER COLUMN PostalCode nvarchar(7) NULL;
                    IF (SELECT max_length FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Customer') AND name = N'Notes') <> 2000 AND NOT EXISTS (SELECT 1 FROM dbo.Customer WHERE LEN(Notes) > 1000) ALTER TABLE dbo.Customer ALTER COLUMN Notes nvarchar(1000) NULL;
                END;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.Service', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.Service', N'IsDeleted') IS NULL
                        ALTER TABLE dbo.Service ADD IsDeleted BIT NOT NULL CONSTRAINT DF_Service_IsDeleted DEFAULT (0) WITH VALUES;
                    IF COL_LENGTH(N'dbo.Service', N'DeletedUtc') IS NULL
                        ALTER TABLE dbo.Service ADD DeletedUtc DATETIME2 NULL;
                END;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.WorkOrder', N'U') IS NOT NULL
                   AND COL_LENGTH(N'dbo.WorkOrder', N'WorkOrderNumber') IS NULL
                    ALTER TABLE dbo.WorkOrder ADD WorkOrderNumber NVARCHAR(32) NULL;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.WorkOrder', N'U') IS NOT NULL
                BEGIN
                    UPDATE dbo.WorkOrder
                    SET WorkOrderNumber = N'WO-' + LEFT(REPLACE(CONVERT(NVARCHAR(36), NEWID()), N'-', N''), 12)
                    WHERE WorkOrderNumber IS NULL OR LTRIM(RTRIM(WorkOrderNumber)) = N'';
                    ALTER TABLE dbo.WorkOrder ALTER COLUMN WorkOrderNumber NVARCHAR(32) NOT NULL;
                    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkOrder') AND name = N'UX_WorkOrder_WorkOrderNumber')
                        CREATE UNIQUE INDEX UX_WorkOrder_WorkOrderNumber ON dbo.WorkOrder(WorkOrderNumber);
                END;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.WorkOrderEvidence', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.WorkOrderEvidence (
                        WorkOrderEvidenceId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_WorkOrderEvidence PRIMARY KEY,
                        WorkOrderId INT NOT NULL,
                        Stage NVARCHAR(10) NOT NULL,
                        Description NVARCHAR(2000) NOT NULL,
                        FileType NVARCHAR(100) NOT NULL,
                        BlobUrl NVARCHAR(260) NOT NULL,
                        UploadedUtc DATETIME2 NOT NULL,
                        UploadedByUserId NVARCHAR(450) NULL,
                        UploadedByName NVARCHAR(256) NOT NULL,
                        CONSTRAINT FK_WorkOrderEvidence_WorkOrder FOREIGN KEY (WorkOrderId) REFERENCES dbo.WorkOrder(WorkOrderId)
                    );
                    CREATE INDEX IX_WorkOrderEvidence_WorkOrderId_UploadedUtc ON dbo.WorkOrderEvidence(WorkOrderId, UploadedUtc);
                END;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.EmployeeAvailability', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.EmployeeAvailability', N'LunchStartTime') IS NULL ALTER TABLE dbo.EmployeeAvailability ADD LunchStartTime TIME NULL;");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.EmployeeAvailability', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.EmployeeAvailability', N'LunchEndTime') IS NULL ALTER TABLE dbo.EmployeeAvailability ADD LunchEndTime TIME NULL;");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.EmployeeAvailability', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.EmployeeAvailability', N'BreakStart') IS NULL ALTER TABLE dbo.EmployeeAvailability ADD BreakStart TIME NULL;");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.EmployeeAvailability', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.EmployeeAvailability', N'BreakEnd') IS NULL ALTER TABLE dbo.EmployeeAvailability ADD BreakEnd TIME NULL;");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.EmployeeAvailability', N'U') IS NOT NULL UPDATE dbo.EmployeeAvailability SET BreakStart = COALESCE(BreakStart, LunchStartTime), BreakEnd = COALESCE(BreakEnd, LunchEndTime) WHERE LunchStartTime IS NOT NULL AND LunchEndTime IS NOT NULL;");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.Service', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.Service', N'IsDeleted') IS NULL ALTER TABLE dbo.Service ADD IsDeleted BIT NOT NULL CONSTRAINT DF_Service_IsDeleted DEFAULT (0);");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.Service', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.Service', N'DeletedUtc') IS NULL ALTER TABLE dbo.Service ADD DeletedUtc DATETIME2 NULL;");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.PartTransaction', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.PartTransaction', N'SupplierId') IS NULL ALTER TABLE dbo.PartTransaction ADD SupplierId INT NULL;");
            await dbContext.Database.ExecuteSqlRawAsync("IF OBJECT_ID(N'dbo.PartTransaction', N'U') IS NOT NULL AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_PartTransaction_Supplier') ALTER TABLE dbo.PartTransaction WITH CHECK ADD CONSTRAINT FK_PartTransaction_Supplier FOREIGN KEY (SupplierId) REFERENCES dbo.Supplier(SupplierId);");
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.EmployeeProfile', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.EmployeeProfile', N'EmploymentType') IS NULL
                        ALTER TABLE dbo.EmployeeProfile ADD EmploymentType NVARCHAR(30) NULL;
                    IF COL_LENGTH(N'dbo.EmployeeProfile', N'SkillsAndQualifications') IS NULL
                        ALTER TABLE dbo.EmployeeProfile ADD SkillsAndQualifications NVARCHAR(2000) NULL;
                END;
                """);

            // Keep this schema change in its own batch: SQL Server compiles the
            // following backfill before executing an ALTER TABLE in that batch.
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.Vehicle', N'U') IS NOT NULL
                   AND COL_LENGTH(N'dbo.Vehicle', N'OwnerFullName') IS NULL
                BEGIN
                    ALTER TABLE dbo.Vehicle ADD OwnerFullName NVARCHAR(260) NULL;
                END;
                """);

            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.AppRole', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.AppRole (
                        AppRoleId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AppRole PRIMARY KEY,
                        RoleKey NVARCHAR(80) NOT NULL,
                        RoleName NVARCHAR(120) NOT NULL,
                        Description NVARCHAR(500) NULL,
                        DisplayOrder INT NOT NULL CONSTRAINT DF_AppRole_DisplayOrder DEFAULT (0),
                        IsSystemProtected BIT NOT NULL CONSTRAINT DF_AppRole_IsSystemProtected DEFAULT (0),
                        IsActive BIT NOT NULL CONSTRAINT DF_AppRole_IsActive DEFAULT (1)
                    );
                END;

                IF OBJECT_ID(N'dbo.RecordsDispositionPolicy', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.RecordsDispositionPolicy (
                        RecordsDispositionPolicyId INT NOT NULL CONSTRAINT PK_RecordsDispositionPolicy PRIMARY KEY,
                        RetentionValue INT NOT NULL CONSTRAINT DF_RecordsDispositionPolicy_RetentionValue DEFAULT (30),
                        RetentionUnit NVARCHAR(20) NOT NULL CONSTRAINT DF_RecordsDispositionPolicy_RetentionUnit DEFAULT (N'Days'),
                        UpdatedUtc DATETIME2 NOT NULL CONSTRAINT DF_RecordsDispositionPolicy_UpdatedUtc DEFAULT (SYSUTCDATETIME()),
                        UpdatedByName NVARCHAR(256) NULL,
                        CONSTRAINT CK_RecordsDispositionPolicy_RetentionValue CHECK (RetentionValue > 0),
                        CONSTRAINT CK_RecordsDispositionPolicy_RetentionUnit CHECK (RetentionUnit IN (N'Days', N'Weeks', N'Months', N'Years'))
                    );
                END;

                IF OBJECT_ID(N'dbo.Vehicle', N'U') IS NOT NULL
                BEGIN
                    UPDATE vehicle
                    SET OwnerFullName = NULLIF(LTRIM(RTRIM(CONCAT(
                        COALESCE(ownership.OwnerFirstName, N''), N' ',
                        COALESCE(ownership.OwnerMiddleName + N' ', N''),
                        COALESCE(ownership.OwnerLastName, N'')
                    ))), N'')
                    FROM dbo.Vehicle vehicle
                    OUTER APPLY (
                        SELECT TOP (1) history.OwnerFirstName, history.OwnerMiddleName, history.OwnerLastName
                        FROM dbo.VehicleOwnership history
                        WHERE history.VehicleId = vehicle.VehicleId
                        ORDER BY history.OwnershipStartUtc DESC, history.VehicleOwnershipId DESC
                    ) ownership
                    WHERE vehicle.OwnerFullName IS NULL;
                END;

                IF OBJECT_ID(N'dbo.ProductListing', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.ProductListing', N'IsArchived') IS NULL
                        ALTER TABLE dbo.ProductListing ADD IsArchived BIT NOT NULL CONSTRAINT DF_ProductListing_IsArchived DEFAULT (0);
                    IF COL_LENGTH(N'dbo.ProductListing', N'IsDeleted') IS NULL
                        ALTER TABLE dbo.ProductListing ADD IsDeleted BIT NOT NULL CONSTRAINT DF_ProductListing_IsDeleted DEFAULT (0);
                    IF COL_LENGTH(N'dbo.ProductListing', N'ArchivedUtc') IS NULL
                        ALTER TABLE dbo.ProductListing ADD ArchivedUtc DATETIME2 NULL;
                    IF COL_LENGTH(N'dbo.ProductListing', N'DeletedUtc') IS NULL
                        ALTER TABLE dbo.ProductListing ADD DeletedUtc DATETIME2 NULL;
                    IF COL_LENGTH(N'dbo.ProductListing', N'ArchiveReason') IS NULL
                        ALTER TABLE dbo.ProductListing ADD ArchiveReason NVARCHAR(500) NULL;
                    IF COL_LENGTH(N'dbo.ProductListing', N'DeleteReason') IS NULL
                        ALTER TABLE dbo.ProductListing ADD DeleteReason NVARCHAR(500) NULL;
                END;

                IF NOT EXISTS (SELECT 1 FROM dbo.RecordsDispositionPolicy WHERE RecordsDispositionPolicyId = 1)
                BEGIN
                    IF COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordsDispositionPolicy'), N'RecordsDispositionPolicyId', 'IsIdentity') = 1
                        SET IDENTITY_INSERT dbo.RecordsDispositionPolicy ON;
                    INSERT INTO dbo.RecordsDispositionPolicy
                        (RecordsDispositionPolicyId, RetentionValue, RetentionUnit, UpdatedUtc, UpdatedByName)
                    VALUES
                        (1, 30, N'Days', SYSUTCDATETIME(), N'System Default');
                    IF COLUMNPROPERTY(OBJECT_ID(N'dbo.RecordsDispositionPolicy'), N'RecordsDispositionPolicyId', 'IsIdentity') = 1
                        SET IDENTITY_INSERT dbo.RecordsDispositionPolicy OFF;
                END;

                IF NOT EXISTS (
                    SELECT 1 FROM sys.indexes
                    WHERE name = N'UX_AppRole_RoleKey'
                      AND object_id = OBJECT_ID(N'dbo.AppRole')
                )
                BEGIN
                    CREATE UNIQUE INDEX UX_AppRole_RoleKey ON dbo.AppRole(RoleKey);
                END;

                MERGE dbo.AppRole AS target
                USING (VALUES
                    (N'RootAdmin', N'Root Administrator', N'System-protected root administrator.', 0, 1, 1),
                    (N'Owner', N'Garage Owner', N'Full garage operations access; permissions are editable.', 10, 0, 1),
                    (N'Administrator', N'Administrator', N'Administrative garage operations access.', 20, 0, 1),
                    (N'Service Advisor', N'Service Advisor', N'Customer intake and service queue access.', 30, 0, 1),
                    (N'Mechanic/Technician', N'Mechanic/Technician', N'Work order and repair workflow access.', 40, 0, 1),
                    (N'Parts Clerk', N'Parts Clerk', N'Inventory and parts workflow access.', 50, 0, 1),
                    (N'Supervisor/QC Inspector', N'Supervisor/QC Inspector', N'Quality control and supervisor access.', 60, 0, 1),
                    (N'Accounting/Cashier', N'Accounting/Cashier', N'Invoice and payment workflow access.', 70, 0, 1)
                ) AS source(RoleKey, RoleName, Description, DisplayOrder, IsSystemProtected, IsActive)
                ON target.RoleKey = source.RoleKey
                WHEN MATCHED AND source.RoleKey = N'RootAdmin' THEN
                    UPDATE SET
                        IsSystemProtected = source.IsSystemProtected
                WHEN NOT MATCHED THEN
                    INSERT (RoleKey, RoleName, Description, DisplayOrder, IsSystemProtected, IsActive)
                    VALUES (source.RoleKey, source.RoleName, source.Description, source.DisplayOrder, source.IsSystemProtected, source.IsActive);

                INSERT INTO dbo.AppRole (RoleKey, RoleName, Description, DisplayOrder, IsSystemProtected, IsActive)
                SELECT DISTINCT u.Role, u.Role, N'Role discovered from existing user accounts.', 500, 0, 1
                FROM dbo.Users u
                WHERE u.Role IS NOT NULL
                  AND LTRIM(RTRIM(u.Role)) <> N''
                  AND NOT EXISTS (
                      SELECT 1
                      FROM dbo.AppRole role
                      WHERE role.RoleKey = u.Role
                  );

                MERGE dbo.Permission AS target
                USING (VALUES
                    (N'Dashboard', N'View', N'dashboard.view', N'View dashboard metrics and activity.'),
                    (N'Dashboard', N'Create', N'dashboard.create', N'Create dashboard records.'),
                    (N'Dashboard', N'Edit', N'dashboard.edit', N'Edit dashboard records.'),
                    (N'Dashboard', N'Delete', N'dashboard.delete', N'Delete dashboard records.'),
                    (N'Dashboard', N'Approve', N'dashboard.approve', N'Approve dashboard workflow items.'),
                    (N'Customers', N'View', N'customers.view', N'View customer records.'),
                    (N'Customers', N'Create', N'customers.create', N'Create customer records.'),
                    (N'Customers', N'Edit', N'customers.edit', N'Edit customer records.'),
                    (N'Customers', N'Delete', N'customers.delete', N'Delete customer records.'),
                    (N'Customers', N'Approve', N'customers.approve', N'Approve customer workflow items.'),
                    (N'Vehicles', N'View', N'vehicles.view', N'View vehicle records.'),
                    (N'Vehicles', N'Create', N'vehicles.create', N'Create vehicle records.'),
                    (N'Vehicles', N'Edit', N'vehicles.edit', N'Edit vehicle records.'),
                    (N'Vehicles', N'Delete', N'vehicles.delete', N'Delete vehicle records.'),
                    (N'Vehicles', N'Approve', N'vehicles.approve', N'Approve vehicle workflow items.'),
                    (N'Appointments', N'View', N'appointments.view', N'View appointments.'),
                    (N'Appointments', N'Create', N'appointments.create', N'Create appointments.'),
                    (N'Appointments', N'Edit', N'appointments.edit', N'Edit appointments.'),
                    (N'Appointments', N'Delete', N'appointments.delete', N'Delete appointments.'),
                    (N'Appointments', N'Approve', N'appointments.approve', N'Approve appointment workflow items.'),
                    (N'Service Queue', N'View', N'servicequeue.view', N'View service queue.'),
                    (N'Service Queue', N'Create', N'servicequeue.create', N'Create service queue items.'),
                    (N'Service Queue', N'Edit', N'servicequeue.edit', N'Edit service queue items.'),
                    (N'Service Queue', N'Delete', N'servicequeue.delete', N'Delete service queue items.'),
                    (N'Service Queue', N'Approve', N'servicequeue.approve', N'Approve service queue workflow items.'),
                    (N'Inspections', N'View', N'inspections.view', N'View inspections.'),
                    (N'Inspections', N'Create', N'inspections.create', N'Create inspections.'),
                    (N'Inspections', N'Edit', N'inspections.edit', N'Edit inspections.'),
                    (N'Inspections', N'Delete', N'inspections.delete', N'Delete inspections.'),
                    (N'Inspections', N'Approve', N'inspections.approve', N'Approve inspections.'),
                    (N'Estimates', N'View', N'estimates.view', N'View estimates.'),
                    (N'Estimates', N'Create', N'estimates.create', N'Create estimates.'),
                    (N'Estimates', N'Edit', N'estimates.edit', N'Edit estimates.'),
                    (N'Estimates', N'Delete', N'estimates.delete', N'Delete estimates.'),
                    (N'Estimates', N'Approve', N'estimates.approve', N'Approve estimates.'),
                    (N'Work Orders', N'View', N'workorders.view', N'View work orders.'),
                    (N'Work Orders', N'Create', N'workorders.create', N'Create work orders.'),
                    (N'Work Orders', N'Edit', N'workorders.edit', N'Edit work orders.'),
                    (N'Work Orders', N'Delete', N'workorders.delete', N'Delete work orders.'),
                    (N'Work Orders', N'Approve', N'workorders.approve', N'Approve work orders.'),
                    (N'Bays', N'View', N'bays.view', N'View service bays.'),
                    (N'Bays', N'Create', N'bays.create', N'Create service bays.'),
                    (N'Bays', N'Edit', N'bays.edit', N'Edit service bays and maintenance.'),
                    (N'Bays', N'Delete', N'bays.delete', N'Delete service bays.'),
                    (N'Bays', N'Approve', N'bays.approve', N'Approve bay workflow items.'),
                    (N'Inventory', N'View', N'inventory.view', N'View inventory.'),
                    (N'Inventory', N'Create', N'inventory.create', N'Create inventory records.'),
                    (N'Inventory', N'Edit', N'inventory.edit', N'Edit inventory records.'),
                    (N'Inventory', N'Delete', N'inventory.delete', N'Delete inventory records.'),
                    (N'Inventory', N'Approve', N'inventory.approve', N'Approve inventory workflow items.'),
                    (N'Labour', N'View', N'labour.view', N'View labour and time tracking.'),
                    (N'Labour', N'Create', N'labour.create', N'Create labour entries.'),
                    (N'Labour', N'Edit', N'labour.edit', N'Edit labour entries.'),
                    (N'Labour', N'Delete', N'labour.delete', N'Delete labour entries.'),
                    (N'Labour', N'Approve', N'labour.approve', N'Approve labour workflow items.'),
                    (N'Tools', N'View', N'tools.view', N'View tools and equipment.'),
                    (N'Tools', N'Create', N'tools.create', N'Create tools and record borrowing.'),
                    (N'Tools', N'Edit', N'tools.edit', N'Edit tools and returns.'),
                    (N'Tools', N'Delete', N'tools.delete', N'Delete tools.'),
                    (N'Tools', N'Approve', N'tools.approve', N'Approve tool workflow items.'),
                    (N'Invoices', N'View', N'invoices.view', N'View invoices.'),
                    (N'Invoices', N'Create', N'invoices.create', N'Create invoices.'),
                    (N'Invoices', N'Edit', N'invoices.edit', N'Edit invoices.'),
                    (N'Invoices', N'Delete', N'invoices.delete', N'Delete invoices.'),
                    (N'Invoices', N'Approve', N'invoices.approve', N'Approve invoice workflow items.'),
                    (N'Records', N'View', N'records.view', N'View archive and records disposition.'),
                    (N'Records', N'Create', N'records.create', N'Create records governance entries.'),
                    (N'Records', N'Edit', N'records.edit', N'Restore records and edit retention settings.'),
                    (N'Records', N'Delete', N'records.delete', N'Permanently delete eligible records.'),
                    (N'Records', N'Approve', N'records.approve', N'Approve records governance actions.'),
                    (N'Reports', N'View', N'reports.view', N'View reports.'),
                    (N'Reports', N'Create', N'reports.create', N'Create reports.'),
                    (N'Reports', N'Edit', N'reports.edit', N'Edit reports.'),
                    (N'Reports', N'Delete', N'reports.delete', N'Delete reports.'),
                    (N'Reports', N'Approve', N'reports.approve', N'Approve reports.'),
                    (N'Employees', N'View', N'employees.view', N'View employees.'),
                    (N'Employees', N'Create', N'employees.create', N'Create employees.'),
                    (N'Employees', N'Edit', N'employees.edit', N'Edit employees.'),
                    (N'Employees', N'Delete', N'employees.delete', N'Delete employees.'),
                    (N'Employees', N'Approve', N'employees.approve', N'Approve employee workflow items.'),
                    (N'Settings', N'View', N'settings.view', N'View settings.'),
                    (N'Suppliers', N'View', N'suppliers.view', N'View suppliers.'),
                    (N'Suppliers', N'Create', N'suppliers.create', N'Create suppliers.'),
                    (N'Suppliers', N'Edit', N'suppliers.edit', N'Edit and deactivate suppliers.'),
                    (N'Services', N'View', N'services.view', N'View service catalog.'),
                    (N'Services', N'Create', N'services.create', N'Create services.'),
                    (N'Services', N'Edit', N'services.edit', N'Edit and deactivate services.'),
                    (N'Settings', N'Create', N'settings.create', N'Create settings records.'),
                    (N'Settings', N'Edit', N'settings.edit', N'Edit settings.'),
                    (N'Settings', N'Delete', N'settings.delete', N'Delete settings records.'),
                    (N'Settings', N'Approve', N'settings.approve', N'Approve settings changes.')
                ) AS source(ModuleName, ActionName, PermissionCode, Description)
                ON target.PermissionCode = source.PermissionCode
                WHEN MATCHED THEN
                    UPDATE SET
                        ModuleName = source.ModuleName,
                        ActionName = source.ActionName,
                        Description = source.Description,
                        IsActive = 1
                WHEN NOT MATCHED THEN
                    INSERT (ModuleName, ActionName, PermissionCode, Description, IsActive)
                    VALUES (source.ModuleName, source.ActionName, source.PermissionCode, source.Description, 1);

                IF OBJECT_ID(N'dbo.Bay', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.Bay', N'BayNumber') IS NULL
                    BEGIN
                        ALTER TABLE dbo.Bay ADD BayNumber NVARCHAR(50) NULL;
                    END;

                    IF COL_LENGTH(N'dbo.Bay', N'IsArchived') IS NULL ALTER TABLE dbo.Bay ADD IsArchived BIT NOT NULL CONSTRAINT DF_Bay_IsArchived DEFAULT (0);
                    IF COL_LENGTH(N'dbo.Bay', N'ArchivedUtc') IS NULL ALTER TABLE dbo.Bay ADD ArchivedUtc DATETIME2 NULL;
                    IF COL_LENGTH(N'dbo.Bay', N'ArchiveReason') IS NULL ALTER TABLE dbo.Bay ADD ArchiveReason NVARCHAR(500) NULL;
                    IF COL_LENGTH(N'dbo.Bay', N'IsDeleted') IS NULL ALTER TABLE dbo.Bay ADD IsDeleted BIT NOT NULL CONSTRAINT DF_Bay_IsDeleted DEFAULT (0);
                    IF COL_LENGTH(N'dbo.Bay', N'DeletedUtc') IS NULL ALTER TABLE dbo.Bay ADD DeletedUtc DATETIME2 NULL;
                    IF COL_LENGTH(N'dbo.Bay', N'DeleteReason') IS NULL ALTER TABLE dbo.Bay ADD DeleteReason NVARCHAR(500) NULL;

                    EXEC(N'UPDATE dbo.Bay
                        SET BayNumber = CONCAT(N''Bay '', BayId)
                        WHERE BayNumber IS NULL OR LTRIM(RTRIM(BayNumber)) = N'''';');
                END;
                """);
        }

        private static async Task EnsureWorkOrderRatingsSchemaAsync(ApplicationDbContext dbContext)
        {
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.WorkOrderCustomerRating', N'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.WorkOrderCustomerRating (
                        WorkOrderCustomerRatingId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_WorkOrderCustomerRating PRIMARY KEY,
                        WorkOrderId int NOT NULL,
                        RatingValue int NOT NULL,
                        Comment nvarchar(1000) NULL,
                        RecordedUtc datetime2 NOT NULL CONSTRAINT DF_WorkOrderCustomerRating_RecordedUtc DEFAULT (SYSUTCDATETIME()),
                        RecordedByName nvarchar(120) NULL,
                        CONSTRAINT FK_WorkOrderCustomerRating_WorkOrder FOREIGN KEY (WorkOrderId) REFERENCES dbo.WorkOrder(WorkOrderId),
                        CONSTRAINT CK_WorkOrderCustomerRating_Value CHECK (RatingValue BETWEEN 1 AND 5),
                        CONSTRAINT UX_WorkOrderCustomerRating_WorkOrder UNIQUE (WorkOrderId)
                    );
                END;
                """);
        }

        private static async Task EnsureVehicleValidationSchemaAsync(ApplicationDbContext dbContext)
        {
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.VehicleOdometerHistory', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.VehicleOdometerHistory', N'IsCorrection') IS NULL
                        ALTER TABLE dbo.VehicleOdometerHistory ADD IsCorrection BIT NOT NULL CONSTRAINT DF_VehicleOdometerHistory_IsCorrection DEFAULT (0) WITH VALUES;
                    IF COL_LENGTH(N'dbo.VehicleOdometerHistory', N'CorrectionReason') IS NULL
                        ALTER TABLE dbo.VehicleOdometerHistory ADD CorrectionReason NVARCHAR(500) NULL;
                END;
                """);
            // Narrow only when existing records fit. Older values remain untouched and can be corrected later.
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.Vehicle', N'U') IS NOT NULL
                BEGIN
                    IF COL_LENGTH(N'dbo.Vehicle', N'Make') > 100 AND NOT EXISTS (SELECT 1 FROM dbo.Vehicle WHERE LEN(Make) > 50)
                        ALTER TABLE dbo.Vehicle ALTER COLUMN Make NVARCHAR(50) NULL;
                    IF COL_LENGTH(N'dbo.Vehicle', N'Model') > 100 AND NOT EXISTS (SELECT 1 FROM dbo.Vehicle WHERE LEN(Model) > 50)
                        ALTER TABLE dbo.Vehicle ALTER COLUMN Model NVARCHAR(50) NULL;
                    IF COL_LENGTH(N'dbo.Vehicle', N'Color') > 60 AND NOT EXISTS (SELECT 1 FROM dbo.Vehicle WHERE LEN(Color) > 30)
                        ALTER TABLE dbo.Vehicle ALTER COLUMN Color NVARCHAR(30) NULL;
                    IF COL_LENGTH(N'dbo.Vehicle', N'LicensePlate') > 20 AND NOT EXISTS (SELECT 1 FROM dbo.Vehicle WHERE LEN(LicensePlate) > 10)
                        ALTER TABLE dbo.Vehicle ALTER COLUMN LicensePlate NVARCHAR(10) NULL;
                    IF COL_LENGTH(N'dbo.Vehicle', N'VIN') > 34 AND NOT EXISTS (SELECT 1 FROM dbo.Vehicle WHERE LEN(VIN) > 17)
                        ALTER TABLE dbo.Vehicle ALTER COLUMN VIN NVARCHAR(17) NULL;
                END;
                """);
            await dbContext.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.Vehicle', N'U') IS NOT NULL
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Vehicle') AND name = N'IX_Vehicle_VIN')
                       AND NOT EXISTS (SELECT 1 FROM dbo.Vehicle WHERE VIN IS NOT NULL GROUP BY VIN HAVING COUNT(*) > 1)
                        CREATE UNIQUE INDEX IX_Vehicle_VIN ON dbo.Vehicle(VIN) WHERE VIN IS NOT NULL;
                    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Vehicle') AND name = N'CK_Vehicle_Odometer_Max')
                        ALTER TABLE dbo.Vehicle WITH NOCHECK ADD CONSTRAINT CK_Vehicle_Odometer_Max CHECK (Odometer IS NULL OR Odometer <= 9999999);
                    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Vehicle') AND name = N'CK_Vehicle_Year_Valid')
                        ALTER TABLE dbo.Vehicle WITH NOCHECK ADD CONSTRAINT CK_Vehicle_Year_Valid CHECK (Year IS NULL OR Year BETWEEN 1900 AND 9999);
                END;
                """);
        }

        private static async Task BackfillLegacyCustomerAddressesAsync(ApplicationDbContext dbContext)
        {
            var customers = await dbContext.Customers
                .Where(customer => customer.StreetName == null && customer.StreetAddress != null)
                .ToListAsync();
            foreach (var customer in customers)
            {
                if (!CustomerAddress.TryParseLegacyStreet(customer.StreetAddress, out var parts) || parts is null) continue;
                customer.UnitNumber = parts.UnitNumber;
                customer.StreetNumber = parts.StreetNumber;
                customer.StreetName = parts.StreetName;
                customer.StreetType = parts.StreetType;
                customer.StreetAddress = null;
            }
            foreach (var customer in await dbContext.Customers.Where(x => x.StreetType != null).ToListAsync())
            {
                var standardized = CustomerContactOptions.StandardizeStreetType(customer.StreetType);
                if (customer.StreetType != standardized) customer.StreetType = standardized;
            }
            await dbContext.SaveChangesAsync();
        }
    }
}
