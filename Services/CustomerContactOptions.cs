using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Backyard_Mech.Services;

public static class CustomerContactOptions
{
    public static readonly (string Name, string Code)[] StreetTypes =
    [
        ("Street", "ST"), ("Avenue", "AVE"), ("Road", "RD"), ("Boulevard", "BLVD"),
        ("Drive", "DR"), ("Court", "CRT"), ("Crescent", "CRES"), ("Lane", "LANE"),
        ("Place", "PL"), ("Terrace", "TERR"), ("Way", "WAY"), ("Trail", "TRAIL"),
        ("Highway", "HWY")
    ];

    public static readonly (string Name, string Code)[] Directions =
    [
        ("North", "N"), ("South", "S"), ("East", "E"), ("West", "W"),
        ("Northeast", "NE"), ("Northwest", "NW"), ("Southeast", "SE"), ("Southwest", "SW")
    ];

    public static readonly (string Name, string Code)[] Provinces =
    [
        ("Alberta", "AB"), ("British Columbia", "BC"), ("Manitoba", "MB"),
        ("New Brunswick", "NB"), ("Newfoundland and Labrador", "NL"),
        ("Northwest Territories", "NT"), ("Nova Scotia", "NS"), ("Nunavut", "NU"),
        ("Ontario", "ON"), ("Prince Edward Island", "PE"), ("Quebec", "QC"),
        ("Saskatchewan", "SK"), ("Yukon", "YT")
    ];

    private static readonly Regex PostalPattern = new(@"^[ABCEGHJ-NPRSTVXY][0-9][ABCEGHJ-NPRSTV-Z] [0-9][ABCEGHJ-NPRSTV-Z][0-9]$", RegexOptions.Compiled);
    private static readonly Regex NamePattern = new(@"^[\p{L}\p{M}]+(?:[ '\-][\p{L}\p{M}]+)*$", RegexOptions.Compiled);
    private static readonly Regex UnitPattern = new(@"^[\p{L}\p{N} -]+$", RegexOptions.Compiled);
    private static readonly Regex StreetNumberPattern = new(@"^[0-9]+[\p{L}]?(?:\s+[0-9]+/[0-9]+)?$", RegexOptions.Compiled);
    private static readonly Regex StreetNamePattern = new(@"^[\p{L}\p{M}\p{N} .'-]+$", RegexOptions.Compiled);
    private static readonly Regex CityPattern = new(@"^[\p{L}\p{M} .'-]+$", RegexOptions.Compiled);
    private static readonly Regex CustomTypePattern = new(@"^[\p{L}\p{M} .'-]+$", RegexOptions.Compiled);
    private static readonly Regex EmailPattern = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled);

    public static string Clean(string? value) => Regex.Replace(value?.Trim() ?? "", @"\s+", " ");

    public static string? StandardizeStreetType(string? value)
    {
        var type = Clean(value);
        if (type.Length == 0) return null;
        var known = StreetTypes.FirstOrDefault(item => item.Code.Equals(type, StringComparison.OrdinalIgnoreCase) || item.Name.Equals(type, StringComparison.OrdinalIgnoreCase));
        return known.Code ?? type.ToUpperInvariant();
    }

    public static string NormalizePhone(string value)
    {
        var digits = new string(value.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length == 11 && digits[0] == '1') digits = digits[1..];
        return digits.Length == 10 ? $"({digits[..3]}) {digits[3..6]}-{digits[6..]}" : value.Trim();
    }

    public static IEnumerable<ValidationResult> Validate(string firstName, string lastName, string email, string? unit,
        string streetNumber, string streetName, string? streetType, string? streetTypeOther,
        string? direction, string city, string province, string postalCode)
    {
        if (!NamePattern.IsMatch(Clean(firstName))) yield return new("Use letters, spaces, hyphens, or apostrophes.", ["FirstName"]);
        if (!NamePattern.IsMatch(Clean(lastName))) yield return new("Use letters, spaces, hyphens, or apostrophes.", ["LastName"]);
        if (!EmailPattern.IsMatch(email.Trim())) yield return new("Enter an email such as john.smith@example.com.", ["Email"]);
        if (!string.IsNullOrWhiteSpace(unit) && !UnitPattern.IsMatch(Clean(unit))) yield return new("Use letters, numbers, spaces, or hyphens.", ["UnitNumber"]);
        if (!StreetNumberPattern.IsMatch(Clean(streetNumber))) yield return new("Use a street number such as 125, 125A, or 125 1/2.", ["StreetNumber"]);
        if (!StreetNamePattern.IsMatch(Clean(streetName))) yield return new("Use letters, numbers, spaces, apostrophes, hyphens, or periods.", ["StreetName"]);
        if (!CityPattern.IsMatch(Clean(city))) yield return new("Use letters, spaces, apostrophes, hyphens, or periods.", ["City"]);
        if (!string.IsNullOrEmpty(streetType) && streetType != "OTHER" && !StreetTypes.Any(item => item.Code == streetType))
            yield return new("Select a valid street type.", ["StreetType"]);
        if (streetType == "OTHER" && (string.IsNullOrWhiteSpace(streetTypeOther) || streetTypeOther.Length > 30 || !CustomTypePattern.IsMatch(Clean(streetTypeOther))))
            yield return new("Enter a custom street type using letters, spaces, hyphens, apostrophes, or periods.", ["StreetTypeOther"]);
        if (!string.IsNullOrEmpty(direction) && !Directions.Any(item => item.Code == direction))
            yield return new("Select a valid street direction.", ["StreetDirection"]);
        if (!Provinces.Any(item => item.Code == province)) yield return new("Select a Canadian province or territory.", ["Province"]);
        var postal = CustomerAddress.NormalizePostalCode(postalCode);
        if (!PostalPattern.IsMatch(postal)) yield return new("Enter a Canadian postal code such as M5V 0M2.", ["PostalCode"]);
        else if (!PostalMatchesProvince(postal[0], province))
            yield return new("The postal code prefix does not match the selected province or territory.", ["PostalCode"]);
    }

    public static bool PostalMatchesProvince(char first, string province) => province switch
    {
        "AB" => first == 'T', "BC" => first == 'V', "MB" => first == 'R',
        "NB" => first == 'E', "NL" => first == 'A', "NT" => first == 'X',
        "NS" => first == 'B', "NU" => first == 'X', "ON" => first is 'K' or 'L' or 'M' or 'N' or 'P',
        "PE" => first == 'C', "QC" => first is 'G' or 'H' or 'J', "SK" => first == 'S',
        "YT" => first == 'Y', _ => false
    };
}
