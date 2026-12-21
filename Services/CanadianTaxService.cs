using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Microsoft.EntityFrameworkCore;

namespace Backyard_Mech.Services;

public sealed record TaxTotals(decimal Subtotal, decimal Discount, decimal TaxableAmount, decimal TaxAmount, decimal Total);

public sealed class CanadianTaxService(ApplicationDbContext db, IConfiguration configuration)
{
    public const string ProvinceCode = "NL";
    public const string CurrencyCode = "CAD";
    public static bool CanManageTax(string? role) => role is "Owner" or "Administrator" or "RootAdmin";

    public async Task<TaxRate?> EffectiveRateAsync(DateTime taxPointUtc)
    {
        var garageTaxPoint = GarageClock.Local(taxPointUtc, configuration);
        var confirmed = await db.GarageSettings.AsNoTracking()
            .AnyAsync(x => x.Id == 1 && x.GstHstRegistrationConfirmed);
        if (!confirmed) return null;
        var rates = await db.TaxRates.AsNoTracking()
            .Where(x => x.ProvinceCode == ProvinceCode && x.Rate >= 0 && x.Rate <= 1 &&
                (!x.EffectiveFrom.HasValue || x.EffectiveFrom <= garageTaxPoint) &&
                (!x.EffectiveTo.HasValue || x.EffectiveTo >= garageTaxPoint))
            .OrderByDescending(x => x.EffectiveFrom).ToListAsync();
        if (rates.Count > 1) throw new InvalidOperationException("Overlapping NL tax rates require administrator correction.");
        return rates.SingleOrDefault();
    }

    public static TaxTotals Calculate(IEnumerable<decimal> lineTotals, decimal discount, decimal rate)
    {
        if (rate is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(rate));
        var subtotal = lineTotals.Sum(x => Math.Round(x, 2, MidpointRounding.AwayFromZero));
        if (discount < 0 || discount > subtotal) throw new ArgumentOutOfRangeException(nameof(discount));
        var taxable = subtotal - discount;
        var tax = Math.Round(taxable * rate, 2, MidpointRounding.AwayFromZero);
        return new TaxTotals(subtotal, discount, taxable, tax, taxable + tax);
    }

    public static void ApplySnapshot(Invoice invoice, TaxRate? rate, TaxTotals totals)
    {
        invoice.TaxRateId = invoice.AppliedTaxRateId = rate?.TaxRateId;
        invoice.AppliedTaxName = rate?.TaxName ?? rate?.Description;
        invoice.AppliedTaxRate = rate?.Rate ?? 0;
        invoice.Subtotal = totals.Subtotal;
        invoice.DiscountAmount = totals.Discount;
        invoice.TaxableAmount = totals.TaxableAmount;
        invoice.TaxAmount = totals.TaxAmount;
        invoice.Total = invoice.TotalAmount = totals.Total;
    }

    public static (decimal Net, decimal Tax) SplitGrossAdjustment(decimal gross, decimal originalRate)
    {
        if (gross < 0 || originalRate is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(gross));
        var tax = Math.Round(gross * originalRate / (1 + originalRate), 2, MidpointRounding.AwayFromZero);
        return (gross - tax, tax);
    }

    public static bool Overlaps(DateTime from, DateTime? to, DateTime otherFrom, DateTime? otherTo) =>
        from <= (otherTo ?? DateTime.MaxValue) && otherFrom <= (to ?? DateTime.MaxValue);
}
