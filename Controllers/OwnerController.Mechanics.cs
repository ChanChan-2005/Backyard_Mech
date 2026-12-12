using Backyard_Mech.Models;
using Microsoft.EntityFrameworkCore;

namespace Backyard_Mech.Controllers;

public partial class OwnerController
{
    private static bool IsMechanicRole(string? role) =>
        string.Equals(role, "Mechanic/Technician", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(role, "Mechanic", StringComparison.OrdinalIgnoreCase);

    private static bool IsMechanicTitle(string? title) =>
        title?.Contains("mechanic", StringComparison.OrdinalIgnoreCase) == true ||
        title?.Contains("technician", StringComparison.OrdinalIgnoreCase) == true;

    private async Task<List<EmployeeProfile>> ActiveMechanicsAsync()
    {
        var profiles = await _dbContext.EmployeeProfiles.AsNoTracking()
            .Where(x => x.IsActive && !x.IsArchived && !x.IsDeleted)
            .OrderBy(x => x.FirstName).ThenBy(x => x.LastName).ToListAsync();
        var userIds = profiles.Select(x => int.TryParse(x.UserId, out var id) ? id : 0)
            .Where(id => id > 0).Distinct().ToArray();
        var accounts = userIds.Length == 0
            ? new Dictionary<int, (bool Active, string Role)>()
            : (await _dbContext.Users.AsNoTracking().Where(x => userIds.Contains(x.Id))
                .Select(x => new { x.Id, x.IsActive, x.Role }).ToListAsync())
                .ToDictionary(x => x.Id, x => (Active: x.IsActive, Role: x.Role));
        return profiles.Where(profile =>
            string.IsNullOrWhiteSpace(profile.UserId)
                ? IsMechanicTitle(profile.JobTitle)
                : int.TryParse(profile.UserId, out var userId) && accounts.TryGetValue(userId, out var account) &&
                    account.Active && IsMechanicRole(account.Role)).ToList();
    }

    private async Task<bool> IsEligibleMechanicAsync(EmployeeProfile? profile)
    {
        if (profile is not { IsActive: true, IsArchived: false, IsDeleted: false }) return false;
        if (string.IsNullOrWhiteSpace(profile.UserId)) return IsMechanicTitle(profile.JobTitle);
        if (!int.TryParse(profile.UserId, out var userId)) return false;
        var account = await _dbContext.Users.AsNoTracking()
            .Where(x => x.Id == userId).Select(x => new { x.IsActive, x.Role }).FirstOrDefaultAsync();
        return account is { IsActive: true } && IsMechanicRole(account.Role);
    }
}
