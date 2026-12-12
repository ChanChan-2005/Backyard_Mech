-- Replace the four empty sample suppliers and add one more fictional supplier.
-- Existing supplier IDs are retained so linked records keep their references.
-- Safe to run more than once.
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;

DECLARE @DemoSuppliers TABLE (
    OldName nvarchar(160) NULL,
    SupplierName nvarchar(160) NOT NULL,
    ContactFirstName nvarchar(120) NOT NULL,
    ContactLastName nvarchar(120) NOT NULL,
    Phone nvarchar(40) NOT NULL,
    Email nvarchar(256) NOT NULL,
    UnitNumber nvarchar(20) NOT NULL,
    StreetNumber nvarchar(20) NOT NULL,
    StreetName nvarchar(150) NOT NULL,
    StreetType nvarchar(30) NOT NULL,
    City nvarchar(120) NOT NULL,
    Province nvarchar(120) NOT NULL,
    PostalCode nvarchar(20) NOT NULL,
    AccountNumber nvarchar(80) NOT NULL
);

INSERT INTO @DemoSuppliers VALUES
    (N'Sample Parts Supplier', N'Lakeshore Motor Parts (Demo)', N'Daniel', N'Park', N'416-555-0157', N'daniel.park@example.com', N'4', N'1250', N'Dufferin', N'Street', N'Toronto', N'Ontario', N'M6H 4C2', N'DEMO-LMP-001'),
    (N'Sample Tire Supplier', N'Summit Tire Distribution (Demo)', N'Olivia', N'Martin', N'905-555-0163', N'olivia.martin@example.com', N'6', N'8500', N'Airport', N'Road', N'Brampton', N'Ontario', N'L6T 5G9', N'DEMO-STD-001'),
    (N'Sample Fluids Supplier', N'Northern Blend Lubricants (Demo)', N'Clara', N'Singh', N'905-555-0141', N'clara.singh@example.com', N'2', N'7000', N'Hurontario', N'Street', N'Mississauga', N'Ontario', N'L5W 1N3', N'DEMO-NBL-001'),
    (N'Sample Electrical Supplier', N'Maple Circuit Auto Electric (Demo)', N'Evan', N'Brooks', N'416-555-0132', N'evan.brooks@example.com', N'9', N'4400', N'Steeles', N'Avenue', N'Toronto', N'Ontario', N'M2R 3W8', N'DEMO-MCAE-001'),
    (NULL, N'Harbourline Auto Supply (Demo)', N'Nadia', N'Reyes', N'416-555-0148', N'nadia.reyes@example.com', N'12', N'245', N'Spadina', N'Avenue', N'Toronto', N'Ontario', N'M5V 2T6', N'DEMO-HAS-001');

UPDATE supplier
SET SupplierName = demo.SupplierName,
    ContactFirstName = demo.ContactFirstName,
    ContactLastName = demo.ContactLastName,
    Phone = demo.Phone,
    Email = demo.Email,
    UnitNumber = demo.UnitNumber,
    StreetNumber = demo.StreetNumber,
    StreetName = demo.StreetName,
    StreetType = demo.StreetType,
    StreetAddress = N'Unit ' + demo.UnitNumber + N', ' + demo.StreetNumber + N' ' + demo.StreetName + N' ' + demo.StreetType,
    City = demo.City,
    Province = demo.Province,
    PostalCode = demo.PostalCode,
    AccountNumber = demo.AccountNumber
FROM dbo.Supplier AS supplier
JOIN @DemoSuppliers AS demo ON supplier.SupplierName = demo.OldName
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.Supplier AS existing
    WHERE existing.SupplierName = demo.SupplierName AND existing.SupplierId <> supplier.SupplierId
);

INSERT INTO dbo.Supplier
    (SupplierName, ContactFirstName, ContactLastName, Phone, Email,
     UnitNumber, StreetNumber, StreetName, StreetType, StreetAddress,
     City, Province, PostalCode, AccountNumber, IsActive)
SELECT demo.SupplierName, demo.ContactFirstName, demo.ContactLastName, demo.Phone, demo.Email,
       demo.UnitNumber, demo.StreetNumber, demo.StreetName, demo.StreetType,
       N'Unit ' + demo.UnitNumber + N', ' + demo.StreetNumber + N' ' + demo.StreetName + N' ' + demo.StreetType,
       demo.City, demo.Province, demo.PostalCode, demo.AccountNumber, 1
FROM @DemoSuppliers AS demo
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.Supplier AS existing WITH (UPDLOCK, HOLDLOCK)
    WHERE existing.SupplierName = demo.SupplierName
);

COMMIT TRANSACTION;
