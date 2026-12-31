using Backyard_Mech.Models;
using Backyard_Mech.Services;
using Microsoft.EntityFrameworkCore;

namespace Backyard_Mech.Data;

public static class StaffAccessSeed
{
    public static async Task EnsureAsync(ApplicationDbContext db)
    {
        foreach(var action in new[]{"View","Create","Edit"})
        {
            var code=PermissionService.BuildPermissionCode("User Access",action);
            if(!await db.Permissions.AnyAsync(x=>x.PermissionCode==code))
                db.Permissions.Add(new Permission {ModuleName="User Access",ActionName=action,PermissionCode=code,Description=$"{action} login accounts and individual access."});
        }
        await db.SaveChangesAsync();
        var definitions=new Dictionary<string,string[]> {
            ["Administrator"]=new[]{"Dashboard","Customers","Vehicles","Appointments","Service Queue","Estimates","Work Orders","Bays","Inventory","Suppliers","Services","Labour","Inspections","Tools","Invoices","Reports","Employees","Settings","User Access"},
            ["Mechanic/Technician"]=new[]{"Work Orders","Labour"},
            ["Supervisor/QC Inspector"]=new[]{"Inspections"},
            ["Accounting/Cashier"]=new[]{"Invoices","Reports"},
            ["Service Advisor"]=new[]{"Dashboard","Customers","Vehicles","Appointments","Service Queue","Estimates","Work Orders"},
            ["Parts Clerk"]=new[]{"Inventory","Suppliers"}
        };
        var permissions=await db.Permissions.Where(x=>x.IsActive).ToListAsync();
        foreach(var definition in definitions)
        {
            var role = await db.AppRoles.SingleOrDefaultAsync(x=>x.RoleKey==definition.Key);
            if (role is null)
            {
                role = new AppRole {RoleKey=definition.Key,RoleName=definition.Key,Description="Master plan role",DisplayOrder=100};
                db.AppRoles.Add(role);
            }
            // Repair built-in roles created without grants, but preserve saved empty permissions.
            if (!role.IsActive || await db.RolePermissions.AnyAsync(x=>x.RoleId==role.RoleKey) ||
                await db.AuditLogEntries.AnyAsync(x=>x.EntityName=="AppRole" && x.EntityId==role.RoleKey &&
                    (x.Action=="Update permissions" || x.Action=="Initialize role defaults"))) continue;
            var codes=definition.Key switch {
                "Mechanic/Technician"=>new[]{"workorders.view","labour.view","labour.create","labour.edit"},
                "Supervisor/QC Inspector"=>new[]{"inspections.view","inspections.create","inspections.approve"},
                "Accounting/Cashier"=>new[]{"invoices.view","invoices.create","invoices.edit","reports.view"},
                _=>Array.Empty<string>()
            };
            foreach(var permission in permissions.Where(x=>definition.Value.Contains(x.ModuleName) &&
                OwnerPermissionCatalog.IsSupportedPermission(x.ModuleName??"",x.ActionName??"") && x.ActionName!="Delete" &&
                (codes.Length==0 || codes.Contains(x.PermissionCode))))
                db.RolePermissions.Add(new RolePermission {RoleId=role.RoleKey,PermissionId=permission.PermissionId});
            db.AuditLogEntries.Add(new AuditLogEntry {
                UserName="System",EntityName="AppRole",EntityId=role.RoleKey,Action="Initialize role defaults",
                TimestampUtc=DateTime.UtcNow,Details="Initialized an unconfigured built-in role. Saved role permissions and user overrides were preserved."
            });
        }
        await db.SaveChangesAsync();
        await EnsureDetailedActionsAsync(db);
        await EnsureSubTabPermissionsAsync(db);
        await EnsureDashboardAndReportRoleDefaultsAsync(db);
    }

    private static async Task EnsureSubTabPermissionsAsync(ApplicationDbContext db)
    {
        var knownCodes = (await db.Permissions.AsNoTracking()
            .Where(permission => permission.PermissionCode != null)
            .Select(permission => permission.PermissionCode!)
            .ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var additions = SubTabPermissionCatalog.Tabs
            .Where(tab => !knownCodes.Contains(tab.Code))
            .Select(tab => new Permission
            {
                ModuleName = tab.PermissionModule,
                ActionName = tab.ActionName,
                PermissionCode = tab.Code,
                Description = $"View the {tab.Label} sub-tab."
            }).ToList();
        if (additions.Count == 0) return;

        db.Permissions.AddRange(additions);
        await db.SaveChangesAsync();

        var rootRoleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Owner", "Administrator" };
        foreach (var permission in additions)
        {
            var tab = SubTabPermissionCatalog.ByActionName(permission.ActionName);
            if (tab is null) continue;
            var eligibleRoles = rootRoleKeys.Contains("Owner") && tab.Page is "ArchiveRecords" or "RecordsDisposition" or "SettingsCategories" or "SettingsRoles" or "Employees"
                ? rootRoleKeys
                : tab.Page switch
                {
                    "PartsManagement" when tab.Value == "parts" => new HashSet<string>(new[] { "Owner", "Administrator", "Mechanic/Technician", "Parts Clerk" }, StringComparer.OrdinalIgnoreCase),
                    "PartsManagement" => new HashSet<string>(new[] { "Owner", "Administrator", "Parts Clerk" }, StringComparer.OrdinalIgnoreCase),
                    _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                };
            var roleRows = await db.AppRoles.AsNoTracking()
                .Where(role => role.IsActive && eligibleRoles.Contains(role.RoleKey))
                .Select(role => role.RoleKey)
                .ToListAsync();
            db.RolePermissions.AddRange(roleRows.Select(roleKey => new RolePermission
            {
                RoleId = roleKey,
                PermissionId = permission.PermissionId
            }));
        }
        await db.SaveChangesAsync();
    }

    private static async Task EnsureDashboardAndReportRoleDefaultsAsync(ApplicationDbContext db)
    {
        var admin = await db.AppRoles.SingleOrDefaultAsync(role => role.RoleKey == "Administrator" && role.IsActive);
        if (admin is not null)
        {
            foreach (var section in DashboardPermissions.Sections)
            {
                var permission = await db.Permissions.SingleOrDefaultAsync(item =>
                    item.PermissionCode == OwnerPermissionCatalog.ActionPermissionCode(section) && item.IsActive);
                if (permission is not null && !await db.RolePermissions.AnyAsync(grant =>
                        grant.RoleId == admin.RoleKey && grant.PermissionId == permission.PermissionId))
                    db.RolePermissions.Add(new RolePermission { RoleId = admin.RoleKey, PermissionId = permission.PermissionId });
            }

            await RemoveRolePermissionAsync(db, admin.RoleKey, OwnerPermissionCatalog.ActionPermissionCode("ProfitabilityReport"));
            var hasSavedAdminConfiguration = await db.AuditLogEntries.AnyAsync(entry =>
                entry.EntityName == "AppRole" && entry.EntityId == admin.RoleKey && entry.Action == "Update permissions");
            if (!hasSavedAdminConfiguration)
                await EnsureDefaultReportGrantAsync(db, admin.RoleKey, "SalesRevenueReport");
        }

        foreach (var roleKey in new[] { "Accounting/Cashier" })
        {
            var hasSavedRoleConfiguration = await db.AuditLogEntries.AnyAsync(entry =>
                entry.EntityName == "AppRole" && entry.EntityId == roleKey && entry.Action == "Update permissions");
            if (!hasSavedRoleConfiguration)
            {
                await RemoveRolePermissionAsync(db, roleKey, OwnerPermissionCatalog.ActionPermissionCode("ProfitabilityReport"));
                await EnsureDefaultReportGrantAsync(db, roleKey, "SalesRevenueReport");
            }
        }

        await db.SaveChangesAsync();
    }

    private static async Task EnsureDefaultReportGrantAsync(ApplicationDbContext db, string roleKey, string actionName)
    {
        var permissionId = await db.Permissions.Where(permission =>
                permission.PermissionCode == OwnerPermissionCatalog.ActionPermissionCode(actionName) && permission.IsActive)
            .Select(permission => (int?)permission.PermissionId).SingleOrDefaultAsync();
        if (permissionId.HasValue && !await db.RolePermissions.AnyAsync(grant =>
                grant.RoleId == roleKey && grant.PermissionId == permissionId.Value))
            db.RolePermissions.Add(new RolePermission { RoleId = roleKey, PermissionId = permissionId.Value });
    }

    private static async Task RemoveRolePermissionAsync(ApplicationDbContext db, string roleKey, string permissionCode)
    {
        var permissionId = await db.Permissions.Where(permission => permission.PermissionCode == permissionCode)
            .Select(permission => (int?)permission.PermissionId).SingleOrDefaultAsync();
        if (!permissionId.HasValue) return;
        var grants = await db.RolePermissions.Where(grant => grant.RoleId == roleKey && grant.PermissionId == permissionId.Value)
            .ToListAsync();
        db.RolePermissions.RemoveRange(grants);
    }

    private static async Task EnsureDetailedActionsAsync(ApplicationDbContext db)
    {
        var knownCodes = (await db.Permissions.AsNoTracking()
            .Where(permission => permission.PermissionCode != null)
            .Select(permission => permission.PermissionCode!)
            .ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var additions = OwnerPermissionCatalog.DetailedActions
            .Where(action => !knownCodes.Contains(OwnerPermissionCatalog.ActionPermissionCode(action.Name)))
            .Select(action => new Permission
            {
                ModuleName = action.Module,
                ActionName = action.Name,
                PermissionCode = OwnerPermissionCatalog.ActionPermissionCode(action.Name),
                Description = $"{OwnerPermissionCatalog.ActionLabel(action.Name)} ({action.Action.ToLowerInvariant()})"
            }).ToList();
        if (additions.Count == 0) return;

        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Permissions.AddRange(additions);
        await db.SaveChangesAsync();
        var existingGrants = await (from grant in db.RolePermissions.AsNoTracking()
            join permission in db.Permissions.AsNoTracking() on grant.PermissionId equals permission.PermissionId
            select new { grant.RoleId, permission.PermissionCode }).ToListAsync();
        var grantedByRole = existingGrants.GroupBy(item => item.RoleId)
            .ToDictionary(group => group.Key,
                group => group.Select(item => item.PermissionCode).Where(code => code != null)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase));
        foreach (var role in await db.AppRoles.AsNoTracking().Where(item => item.IsActive && !item.IsSystemProtected).ToListAsync())
        {
            if (!grantedByRole.TryGetValue(role.RoleKey, out var grants)) continue;
            foreach (var permission in additions)
            {
                // Section visibility is explicitly assigned by the administrator, never inferred from page access.
                if (DashboardPermissions.Sections.Contains(permission.ActionName)) continue;
                if (permission.ActionName == "ManageStaffRolePermissions") continue;
                if (permission.ActionName == "ProfitabilityReport"
                    && role.RoleKey is "Administrator" or "Accounting/Cashier") continue;
                var requirement = OwnerPermissionCatalog.Resolve(permission.ActionName!);
                if (requirement is null || !grants.Contains(PermissionService.BuildPermissionCode(requirement.Value.Module, "View"))
                    || !grants.Contains(PermissionService.BuildPermissionCode(requirement.Value.Module, requirement.Value.Action))) continue;
                db.RolePermissions.Add(new RolePermission { RoleId = role.RoleKey, PermissionId = permission.PermissionId });
            }
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
