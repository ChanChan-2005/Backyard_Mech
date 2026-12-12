-- Starter data for the local demo database. Supplier contacts are fictional;
-- service prices remain zero until the shop sets its own rates.
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;

INSERT INTO dbo.Supplier
    (SupplierName, ContactFirstName, ContactLastName, Phone, Email,
     UnitNumber, StreetNumber, StreetName, StreetType, StreetAddress,
     City, Province, PostalCode, AccountNumber, IsActive)
SELECT seed.Name, seed.FirstName, seed.LastName, seed.Phone, seed.Email,
       seed.UnitNumber, seed.StreetNumber, seed.StreetName, seed.StreetType,
       N'Unit ' + seed.UnitNumber + N', ' + seed.StreetNumber + N' ' + seed.StreetName + N' ' + seed.StreetType,
       seed.City, seed.Province, seed.PostalCode, seed.AccountNumber, 1
FROM (VALUES
    (N'Lakeshore Motor Parts (Demo)', N'Daniel', N'Park', N'416-555-0157', N'daniel.park@example.com', N'4', N'1250', N'Dufferin', N'Street', N'Toronto', N'Ontario', N'M6H 4C2', N'DEMO-LMP-001'),
    (N'Summit Tire Distribution (Demo)', N'Olivia', N'Martin', N'905-555-0163', N'olivia.martin@example.com', N'6', N'8500', N'Airport', N'Road', N'Brampton', N'Ontario', N'L6T 5G9', N'DEMO-STD-001'),
    (N'Northern Blend Lubricants (Demo)', N'Clara', N'Singh', N'905-555-0141', N'clara.singh@example.com', N'2', N'7000', N'Hurontario', N'Street', N'Mississauga', N'Ontario', N'L5W 1N3', N'DEMO-NBL-001'),
    (N'Maple Circuit Auto Electric (Demo)', N'Evan', N'Brooks', N'416-555-0132', N'evan.brooks@example.com', N'9', N'4400', N'Steeles', N'Avenue', N'Toronto', N'Ontario', N'M2R 3W8', N'DEMO-MCAE-001'),
    (N'Harbourline Auto Supply (Demo)', N'Nadia', N'Reyes', N'416-555-0148', N'nadia.reyes@example.com', N'12', N'245', N'Spadina', N'Avenue', N'Toronto', N'Ontario', N'M5V 2T6', N'DEMO-HAS-001')
) AS seed(Name, FirstName, LastName, Phone, Email, UnitNumber, StreetNumber, StreetName, StreetType, City, Province, PostalCode, AccountNumber)
WHERE NOT EXISTS (SELECT 1 FROM dbo.Supplier existing WHERE existing.SupplierName = seed.Name);

INSERT INTO dbo.ServiceCategory (CategoryName, Description, IsActive)
SELECT seed.Name, seed.Description, 1
FROM (VALUES
    (N'General Maintenance', N'Routine maintenance and inspections'),
    (N'Diagnostics', N'Fault finding and system testing'),
    (N'Brakes', N'Brake inspection and repair'),
    (N'Tires & Wheels', N'Tire and wheel services'),
    (N'Cooling System', N'Cooling system service'),
    (N'Electrical', N'Electrical and charging services'),
    (N'Air Conditioning', N'Air conditioning service')
) AS seed(Name, Description)
WHERE NOT EXISTS (SELECT 1 FROM dbo.ServiceCategory existing WHERE existing.CategoryName = seed.Name);

INSERT INTO dbo.Service (ServiceCategoryId, ServiceName, Description, DefaultPrice, DefaultEstimatedHours, IsActive)
SELECT category.ServiceCategoryId, seed.Name,
    N'Starter catalog entry. Confirm the scope, labour time, and price before quoting.',
    0.00, seed.Hours, 1
FROM (VALUES
    (N'General Maintenance', N'Engine Oil and Filter Change', CAST(1.00 AS decimal(8,2))),
    (N'General Maintenance', N'Multi-Point Inspection', 0.50),
    (N'General Maintenance', N'Scheduled Maintenance Service', 1.50),
    (N'Diagnostics', N'Check Engine Light Diagnosis', 1.00),
    (N'Diagnostics', N'Electrical System Diagnosis', 1.00),
    (N'Diagnostics', N'Pre-Purchase Inspection', 1.50),
    (N'Brakes', N'Brake System Inspection', 0.50),
    (N'Brakes', N'Front Brake Pad Replacement', 1.50),
    (N'Brakes', N'Rear Brake Pad Replacement', 1.50),
    (N'Brakes', N'Brake Fluid Exchange', 1.00),
    (N'Tires & Wheels', N'Tire Rotation', 0.50),
    (N'Tires & Wheels', N'Tire Mount and Balance', 1.50),
    (N'Tires & Wheels', N'Wheel Alignment', 1.50),
    (N'Cooling System', N'Cooling System Inspection', 1.00),
    (N'Cooling System', N'Coolant Flush', 1.50),
    (N'Electrical', N'Battery and Charging Test', 0.50),
    (N'Electrical', N'Battery Replacement', 0.50),
    (N'Air Conditioning', N'Air Conditioning Diagnostic', 1.00)
) AS seed(CategoryName, Name, Hours)
INNER JOIN dbo.ServiceCategory category ON category.CategoryName = seed.CategoryName
WHERE NOT EXISTS (SELECT 1 FROM dbo.Service existing WHERE existing.ServiceName = seed.Name);

COMMIT TRANSACTION;
