using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace Backyard_Mech.Services;

public static class VehicleInputRules
{
    private static readonly Regex NamePattern = new(@"^[\p{L}\p{N} .,'&()/+\-]+$", RegexOptions.Compiled);
    private static readonly Regex ColorPattern = new(@"^[\p{L}]+(?:[ \-][\p{L}]+)*$", RegexOptions.Compiled);
    private static readonly Regex PlatePattern = new(@"^[A-Z0-9]+(?:[ \-][A-Z0-9]+)*$", RegexOptions.Compiled);
    private static readonly Regex VinPattern = new(@"^[A-HJ-NPR-Z0-9]{17}$", RegexOptions.Compiled);
    private const string Transliteration = "0123456789ABCDEFGHJKLMNPRSTUVWXYZ";
    private static readonly int[] Values = { 0,1,2,3,4,5,6,7,8,9,1,2,3,4,5,6,7,8,1,2,3,4,5,7,9,2,3,4,5,6,7,8,9 };
    private static readonly int[] Weights = { 8,7,6,5,4,3,2,10,0,9,8,7,6,5,4,3,2 };

    public static string NormalizePlate(string? value) => Regex.Replace(value?.Trim().ToUpperInvariant() ?? "", @" +", " ");
    public static string NormalizeVin(string? value) => value?.Trim().ToUpperInvariant() ?? "";

    public static bool ValidVin(string vin)
    {
        if (!VinPattern.IsMatch(vin)) return false;
        var sum = 0;
        for (var i = 0; i < vin.Length; i++)
        {
            var position = Transliteration.IndexOf(vin[i]);
            if (position < 0) return false;
            sum += Values[position] * Weights[i];
        }
        var check = sum % 11;
        return vin[8] == (check == 10 ? 'X' : (char)('0' + check));
    }

    public static IEnumerable<ValidationResult> Validate(string? make, string? model, string? year, string? color,
        string? plateInput, string? vinInput, int? odometer, bool validateOdometer = true, bool validateVin = true)
    {
        if (string.IsNullOrWhiteSpace(make) || make.Trim().Length > 50 || !NamePattern.IsMatch(make.Trim()))
            yield return new ValidationResult("Make is required and must use at most 50 letters, numbers, spaces, or common vehicle-name punctuation.", new[] { "Make" });
        if (string.IsNullOrWhiteSpace(model) || model.Trim().Length > 50 || !NamePattern.IsMatch(model.Trim()))
            yield return new ValidationResult("Model is required and must use at most 50 letters, numbers, spaces, or common vehicle-name punctuation.", new[] { "Model" });
        if (year is null || !Regex.IsMatch(year, @"^[0-9]{4}$") || !int.TryParse(year, out var modelYear) || modelYear < 1900 || modelYear > DateTime.Now.Year + 1)
            yield return new ValidationResult($"Enter a four-digit model year from 1900 through {DateTime.Now.Year + 1}.", new[] { "Year" });
        if (!string.IsNullOrWhiteSpace(color) && (color.Trim().Length > 30 || !ColorPattern.IsMatch(color.Trim())))
            yield return new ValidationResult("Color must use at most 30 letters, spaces, or hyphens.", new[] { "Color" });
        var plate = NormalizePlate(plateInput);
        if (string.IsNullOrWhiteSpace(plateInput) || plateInput.Length > 10 || plate.Length > 10 ||
            plate.Count(char.IsLetterOrDigit) > 8 || !PlatePattern.IsMatch(plate))
            yield return new ValidationResult("Enter a plate with at most 10 characters and eight letters or digits; use only single internal spaces or hyphens.", new[] { "LicensePlate" });
        var vin = NormalizeVin(vinInput);
        if (validateVin && (vinInput is null || vinInput.Length > 17 || !ValidVin(vin)))
            yield return new ValidationResult("Enter a valid 17-character VIN with the correct check digit (letters I, O, and Q are not allowed).", new[] { "VIN" });
        if (validateOdometer && odometer is < 0 or > 9999999)
            yield return new ValidationResult("Odometer must be a whole number from 0 to 9,999,999 kilometres.", new[] { "Odometer" });
    }
}
