using System.Text.RegularExpressions;
using Backyard_Mech.Models;

namespace Backyard_Mech.Services;

public sealed record CustomerStreetParts(string? UnitNumber, string StreetNumber, string StreetName, string StreetType);

public static class CustomerAddress
{
    private static readonly Regex StreetPattern = new(
        @"^(?<number>\d+[A-Za-z]?(?:-\d+[A-Za-z]?)?)\s+(?<name>.+?)\s+(?<type>Street|Avenue|Road|Boulevard|Drive|Lane|Court|Crescent|Place|Terrace|Trail|Way|Circle|Highway|Parkway|Route)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex UnitPattern = new(
        @"^(?:Unit|Suite|Apt|Apartment)\s+(?<unit>[A-Za-z0-9-]+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool TryParseLegacyStreet(string? value, out CustomerStreetParts? parts)
    {
        parts = null;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var segments = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length is < 1 or > 2) return false;

        var street = segments[0];
        string? unit = null;
        if (segments.Length == 2)
        {
            var secondUnit = UnitPattern.Match(segments[1]);
            var firstUnit = UnitPattern.Match(segments[0]);
            if (secondUnit.Success) unit = secondUnit.Groups["unit"].Value;
            else if (firstUnit.Success)
            {
                unit = firstUnit.Groups["unit"].Value;
                street = segments[1];
            }
            else return false;
        }

        var match = StreetPattern.Match(street);
        if (!match.Success) return false;
        parts = new CustomerStreetParts(unit, match.Groups["number"].Value,
            match.Groups["name"].Value, match.Groups["type"].Value);
        return true;
    }

    public static string NormalizePostalCode(string value)
    {
        var code = value.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant();
        return code.Length == 6 ? code.Insert(3, " ") : value.Trim().ToUpperInvariant();
    }

    public static string Format(Customer customer)
    {
        var street = string.IsNullOrWhiteSpace(customer.StreetName)
            ? customer.StreetAddress ?? string.Empty
            : string.Join(" ", new[] { customer.StreetNumber, customer.StreetName, customer.StreetType, customer.StreetDirection }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
        if (!string.IsNullOrWhiteSpace(customer.StreetName) && !string.IsNullOrWhiteSpace(customer.UnitNumber))
            street = $"{customer.UnitNumber}-{street}";
        var location = string.Join(" ", new[] { customer.City, customer.Province, customer.PostalCode }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        return string.Join("\n", new[] { street, location, "CANADA" }
            .Where(value => !string.IsNullOrWhiteSpace(value)))
            .ToUpperInvariant();
    }
}
