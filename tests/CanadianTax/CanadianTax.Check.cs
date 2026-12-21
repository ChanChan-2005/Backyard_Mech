using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Backyard_Mech.Services;
using Microsoft.EntityFrameworkCore;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var standard = CanadianTaxService.Calculate(new[] { 100m, 200m }, 0, 0.15m);
Check(standard.Subtotal == 300m && standard.TaxAmount == 45m && standard.Total == 345m, "multiple taxable lines at 15% HST");
var discounted = CanadianTaxService.Calculate(new[] { 100m, 200m }, 20m, 0.15m);
Check(discounted.TaxableAmount == 280m && discounted.TaxAmount == 42m && discounted.Total == 322m, "discount reduces taxable base");
var partial = CanadianTaxService.Calculate(new[] { 200m }, 0, 0.15m);
Check(partial.Total == 230m, "partial approval uses approved lines");
Check(CanadianTaxService.Calculate(new[] { 0.10m }, 0, 0.15m).TaxAmount == 0.02m, "round half cent away from zero");
Check(CanadianTaxService.Overlaps(new DateTime(2027, 1, 1), null, new DateTime(2027, 2, 1), null), "overlapping open-ended dates");
Check(!CanadianTaxService.Overlaps(new DateTime(2027, 1, 1), new DateTime(2027, 1, 31), new DateTime(2027, 2, 1), null), "non-overlapping dates");
Check(CanadianTaxService.CanManageTax("Owner") && CanadianTaxService.CanManageTax("Administrator") &&
    !CanadianTaxService.CanManageTax("Cashier") && !CanadianTaxService.CanManageTax("Mechanic/Technician"), "tax administration roles");
var (net, tax) = CanadianTaxService.SplitGrossAdjustment(115m, 0.15m);
Check(net == 100m && tax == 15m, "credit or refund uses original invoice HST");

var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
await using var db = new ApplicationDbContext(options);
db.GarageSettings.Add(new GarageSettings { Id = 1 });
db.TaxRates.AddRange(
    new TaxRate { TaxRateId = 1, Description = "HST", ProvinceCode = "NL", Rate = 0.15m, EffectiveFrom = new DateTime(2026, 1, 1), EffectiveTo = new DateTime(2026, 12, 31, 23, 59, 59) },
    new TaxRate { TaxRateId = 2, Description = "HST", ProvinceCode = "NL", Rate = 0.16m, EffectiveFrom = new DateTime(2027, 1, 1) });
await db.SaveChangesAsync();
var service = new CanadianTaxService(db, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
Check(await service.EffectiveRateAsync(new DateTime(2026, 12, 1)) is null, "registration confirmation gates collection");
db.GarageSettings.Single().GstHstRegistrationConfirmed = true;
await db.SaveChangesAsync();
var oldRate = await service.EffectiveRateAsync(new DateTime(2026, 12, 1));
var invoice = new Invoice();
CanadianTaxService.ApplySnapshot(invoice, oldRate, standard);
db.Invoices.Add(invoice);
await db.SaveChangesAsync();
Check((await service.EffectiveRateAsync(new DateTime(2027, 1, 1, 2, 0, 0)))?.Rate == 0.15m,
    "effective date follows Newfoundland local time");
var futureRate = await service.EffectiveRateAsync(new DateTime(2027, 1, 1, 12, 0, 0));
db.ChangeTracker.Clear();
var storedInvoice = await db.Invoices.SingleAsync();
Check(futureRate?.Rate == 0.16m && storedInvoice.AppliedTaxRate == 0.15m && storedInvoice.TaxAmount == 45m && storedInvoice.AppliedTaxRateId == 1,
    "future rate does not change finalized invoice snapshot");
db.TaxRates.Add(new TaxRate { TaxRateId = 3, Description = "HST", ProvinceCode = "NL", Rate = 0.17m, EffectiveFrom = new DateTime(2027, 1, 1) });
await db.SaveChangesAsync();
try
{
    await service.EffectiveRateAsync(new DateTime(2027, 2, 1));
    throw new Exception("overlapping active rates were accepted");
}
catch (InvalidOperationException)
{
    Console.WriteLine("PASS overlapping effective rates stop tax selection");
}
