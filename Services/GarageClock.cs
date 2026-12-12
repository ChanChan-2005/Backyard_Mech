namespace Backyard_Mech.Services;

public static class GarageClock
{
    public const string DefaultTimeZoneId = "America/St_Johns";

    public static string Label(IConfiguration configuration) =>
        Zone(configuration).Id == "America/St_Johns" ? "Newfoundland Time" : Zone(configuration).Id;

    public static TimeZoneInfo Zone(IConfiguration configuration) =>
        TimeZoneInfo.FindSystemTimeZoneById(configuration["GarageTimeZone"] ?? DefaultTimeZoneId);

    public static DateTime Now(IConfiguration configuration) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone(configuration));

    public static DateTime Local(DateTime utc, IConfiguration configuration) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone(configuration));

    public static DateTime? Local(DateTime? utc, IConfiguration configuration) =>
        utc.HasValue ? Local(utc.Value, configuration) : null;
}
