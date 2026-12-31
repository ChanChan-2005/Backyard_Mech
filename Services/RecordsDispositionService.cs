using Backyard_Mech.Data;
using Backyard_Mech.Models;
using Microsoft.EntityFrameworkCore;

namespace Backyard_Mech.Services
{
    public sealed class RecordsDispositionService
    {
        private readonly ApplicationDbContext _dbContext;
        private readonly ILogger<RecordsDispositionService> _logger;

        public RecordsDispositionService(ApplicationDbContext dbContext, ILogger<RecordsDispositionService> logger)
        {
            _dbContext = dbContext;
            _logger = logger;
        }

        public async Task<RecordsDispositionPolicy> GetPolicyAsync(CancellationToken cancellationToken = default)
        {
            return await _dbContext.RecordsDispositionPolicies
                .AsNoTracking()
                .FirstOrDefaultAsync(policy => policy.RecordsDispositionPolicyId == 1, cancellationToken)
                ?? new RecordsDispositionPolicy();
        }

        public static bool IsValidPolicy(int value, string? unit) =>
            value is >= 1 and <= 10000 && unit is ("Days" or "Weeks" or "Months" or "Years");

        public async Task SavePolicyAsync(int value, string unit, string updatedByName, CancellationToken cancellationToken = default)
        {
            if (!IsValidPolicy(value, unit))
                throw new ArgumentException("Invalid records disposition retention period.");
            var policy = await _dbContext.RecordsDispositionPolicies
                .FirstOrDefaultAsync(item => item.RecordsDispositionPolicyId == 1, cancellationToken);

            if (policy is null)
            {
                policy = new RecordsDispositionPolicy { RecordsDispositionPolicyId = 1 };
                _dbContext.RecordsDispositionPolicies.Add(policy);
            }

            policy.RetentionValue = value;
            policy.RetentionUnit = unit;
            policy.UpdatedUtc = DateTime.UtcNow;
            policy.UpdatedByName = updatedByName;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        public async Task<int> PurgeEligibleAsync(CancellationToken cancellationToken = default)
        {
            var policy = await GetPolicyAsync(cancellationToken);
            if (!IsValidPolicy(policy.RetentionValue, policy.RetentionUnit))
            {
                _logger.LogError("Automatic deletion suspended because the saved retention period is invalid.");
                return 0;
            }
            var now = DateTime.UtcNow;
            var candidates = new List<(string Type, int Id)>();

            async Task CollectAsync(IQueryable<DeletionCandidate> query, string type)
            {
                foreach (var item in await query.ToListAsync(cancellationToken))
                {
                    if (CalculateEligibleUtc(item.DeletedUtc, policy.RetentionValue, policy.RetentionUnit) <= now)
                        candidates.Add((type, item.Id));
                }
            }

            await CollectAsync(_dbContext.EmployeeProfiles.Where(x => x.IsDeleted && x.DeletedUtc != null)
                .Select(x => new DeletionCandidate(x.EmployeeProfileId, x.DeletedUtc!.Value)), "Employee");
            await CollectAsync(_dbContext.Customers.Where(x => x.IsDeleted && x.DeletedUtc != null)
                .Select(x => new DeletionCandidate(x.CustomerId, x.DeletedUtc!.Value)), "Customer");
            await CollectAsync(_dbContext.Vehicles.Where(x => x.IsDeleted && x.DeletedUtc != null)
                .Select(x => new DeletionCandidate(x.VehicleId, x.DeletedUtc!.Value)), "Vehicle");
            await CollectAsync(_dbContext.Parts.Where(x => x.IsDeleted && x.DeletedUtc != null)
                .Select(x => new DeletionCandidate(x.PartId, x.DeletedUtc!.Value)), "Part");
            await CollectAsync(_dbContext.ProductListings.Where(x => x.IsDeleted && x.DeletedUtc != null)
                .Select(x => new DeletionCandidate(x.ProductListingId, x.DeletedUtc!.Value)), "Product Listing");
            await CollectAsync(_dbContext.Tools.Where(x => x.IsDeleted && x.DeletedUtc != null)
                .Select(x => new DeletionCandidate(x.ToolId, x.DeletedUtc!.Value)), "Tool");
            await CollectAsync(_dbContext.Bays.Where(x => x.IsDeleted && x.DeletedUtc != null)
                .Select(x => new DeletionCandidate(x.BayId, x.DeletedUtc!.Value)), "Bay");

            var deletedCount = 0;
            foreach (var candidate in candidates)
            {
                try
                {
                    var result = await DeletePermanentlyAsync(candidate.Type, candidate.Id, "Automatic Retention Cleanup", cancellationToken);
                    if (result.Success)
                    {
                        deletedCount++;
                    }
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Automatic permanent deletion failed for {RecordType} {RecordId}.", candidate.Type, candidate.Id);
                }
            }

            return deletedCount;
        }

        public async Task<PermanentDeletionResult> DeletePermanentlyAsync(
            string recordType,
            int recordId,
            string deletedByName,
            CancellationToken cancellationToken = default)
        {
            var normalizedType = NormalizeRecordType(recordType);
            if (recordId <= 0 || string.IsNullOrWhiteSpace(normalizedType))
            {
                return new PermanentDeletionResult(false, "The selected record is invalid.");
            }

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            string? recordName = null;

            switch (normalizedType)
            {
                case "Employee":
                {
                    var employee = await _dbContext.EmployeeProfiles
                        .FirstOrDefaultAsync(item => item.EmployeeProfileId == recordId && item.IsDeleted, cancellationToken);
                    if (employee is null) return new PermanentDeletionResult(false, "Employee record was not found in records disposition.");

                    recordName = $"{employee.FirstName} {employee.LastName}".Trim();
                    await _dbContext.EmployeeRateHistories.Where(item => item.EmployeeProfileId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.EmployeeProfileId, (int?)null), cancellationToken);
                    await _dbContext.EmployeeAvailabilities.Where(item => item.EmployeeProfileId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.EmployeeProfileId, (int?)null), cancellationToken);
                    await _dbContext.EmployeeAvailabilityExceptions.Where(item => item.EmployeeProfileId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.EmployeeProfileId, (int?)null), cancellationToken);
                    _dbContext.EmployeeProfiles.Remove(employee);
                    break;
                }
                case "Customer":
                {
                    var customer = await _dbContext.Customers
                        .FirstOrDefaultAsync(item => item.CustomerId == recordId && item.IsDeleted, cancellationToken);
                    if (customer is null) return new PermanentDeletionResult(false, "Customer record was not found in records disposition.");

                    recordName = $"{customer.FirstName} {customer.LastName}".Trim();
                    var customerName = recordName;
                    var customerVehicleIds = await _dbContext.VehicleOwnerships.AsNoTracking()
                        .Where(item => item.CustomerId == recordId && item.VehicleId != null)
                        .Select(item => item.VehicleId!.Value)
                        .Distinct()
                        .ToListAsync(cancellationToken);
                    if (!string.IsNullOrWhiteSpace(customerName) && customerVehicleIds.Count > 0)
                    {
                        await _dbContext.Vehicles
                            .Where(item => customerVehicleIds.Contains(item.VehicleId) && (item.OwnerFullName == null || item.OwnerFullName == ""))
                            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.OwnerFullName, customerName), cancellationToken);
                    }
                    await _dbContext.VehicleOwnerships.Where(item => item.CustomerId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.CustomerId, (int?)null), cancellationToken);
                    await _dbContext.Appointments.Where(item => item.CustomerId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.CustomerId, (int?)null), cancellationToken);
                    await _dbContext.Invoices.Where(item => item.CustomerId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.CustomerId, (int?)null), cancellationToken);
                    _dbContext.Customers.Remove(customer);
                    break;
                }
                case "Vehicle":
                {
                    var vehicle = await _dbContext.Vehicles
                        .FirstOrDefaultAsync(item => item.VehicleId == recordId && item.IsDeleted, cancellationToken);
                    if (vehicle is null) return new PermanentDeletionResult(false, "Vehicle record was not found in records disposition.");

                    recordName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}".Trim();
                    await _dbContext.VehicleOwnerships.Where(item => item.VehicleId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.VehicleId, (int?)null), cancellationToken);
                    await _dbContext.Appointments.Where(item => item.VehicleId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.VehicleId, (int?)null), cancellationToken);
                    await _dbContext.VehicleOdometerHistories.Where(item => item.VehicleId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.VehicleId, (int?)null), cancellationToken);
                    _dbContext.Vehicles.Remove(vehicle);
                    break;
                }
                case "Part":
                {
                    var part = await _dbContext.Parts
                        .FirstOrDefaultAsync(item => item.PartId == recordId && item.IsDeleted, cancellationToken);
                    if (part is null) return new PermanentDeletionResult(false, "Part record was not found in records disposition.");

                    recordName = part.Name;
                    await _dbContext.PartTransactions.Where(item => item.PartId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.PartId, (int?)null), cancellationToken);
                    await _dbContext.EstimateRevisionLineItems.Where(item => item.PartId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.PartId, (int?)null), cancellationToken);
                    await _dbContext.ProductListings.Where(item => item.PartId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.PartId, (int?)null), cancellationToken);
                    _dbContext.Parts.Remove(part);
                    break;
                }
                case "Product Listing":
                {
                    var listing = await _dbContext.ProductListings
                        .FirstOrDefaultAsync(item => item.ProductListingId == recordId && item.IsDeleted, cancellationToken);
                    if (listing is null) return new PermanentDeletionResult(false, "Product listing was not found in records disposition.");

                    recordName = listing.ListingTitle;
                    _dbContext.ProductListings.Remove(listing);
                    break;
                }
                case "Tool":
                {
                    var tool = await _dbContext.Tools
                        .FirstOrDefaultAsync(item => item.ToolId == recordId && item.IsDeleted, cancellationToken);
                    if (tool is null) return new PermanentDeletionResult(false, "Tool record was not found in records disposition.");

                    recordName = tool.Name;
                    await _dbContext.ToolCheckouts.Where(item => item.ToolId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ToolId, (int?)null), cancellationToken);
                    await _dbContext.ToolMaintenances.Where(item => item.ToolId == recordId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ToolId, (int?)null), cancellationToken);
                    _dbContext.Tools.Remove(tool);
                    break;
                }
                case "Bay":
                {
                    var bay = await _dbContext.Bays
                        .FirstOrDefaultAsync(item => item.BayId == recordId && item.IsDeleted, cancellationToken);
                    if (bay is null) return new PermanentDeletionResult(false, "Bay record was not found in records disposition.");

                    var hasHistory = await _dbContext.Appointments.AnyAsync(item => item.BayId == recordId, cancellationToken)
                        || await _dbContext.WorkOrders.AnyAsync(item => item.BayId == recordId, cancellationToken)
                        || await _dbContext.BayMaintenanceSchedules.AnyAsync(item => item.BayId == recordId, cancellationToken);
                    if (hasHistory)
                    {
                        return new PermanentDeletionResult(false, "Bay cannot be permanently deleted while appointment, work-order, or maintenance history references it.");
                    }

                    recordName = bay.Name;
                    _dbContext.Bays.Remove(bay);
                    break;
                }
            }

            _dbContext.AuditLogEntries.Add(new AuditLogEntry
            {
                UserName = deletedByName,
                Action = "Permanent Delete",
                EntityName = normalizedType,
                EntityId = recordId.ToString(),
                TimestampUtc = DateTime.UtcNow,
                Details = $"Permanently deleted {normalizedType.ToLowerInvariant()} record '{recordName ?? recordId.ToString()}' from records disposition."
            });

            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new PermanentDeletionResult(true, $"{normalizedType} permanently deleted.");
        }

        public static DateTime CalculateEligibleUtc(DateTime deletedUtc, int value, string unit)
        {
            var amount = Math.Max(1, value);
            unit = NormalizeUnit(unit);
            if (unit == "Years" && amount > 9999 - deletedUtc.Year ||
                unit == "Months" && amount > (9999 - deletedUtc.Year) * 12 + 12 - deletedUtc.Month ||
                unit is "Days" or "Weeks" && (long)amount * (unit == "Weeks" ? 7 : 1) > (DateTime.MaxValue.Date - deletedUtc.Date).Days)
                return DateTime.MaxValue;
            return unit switch
            {
                "Weeks" => deletedUtc.AddDays(amount * 7),
                "Months" => deletedUtc.AddMonths(amount),
                "Years" => deletedUtc.AddYears(amount),
                _ => deletedUtc.AddDays(amount)
            };
        }

        private sealed record DeletionCandidate(int Id, DateTime DeletedUtc);

        public static string NormalizeUnit(string? unit)
        {
            return unit?.Trim().ToLowerInvariant() switch
            {
                "week" or "weeks" => "Weeks",
                "month" or "months" => "Months",
                "year" or "years" => "Years",
                _ => "Days"
            };
        }

        private static string NormalizeRecordType(string? recordType)
        {
            return recordType?.Trim().ToLowerInvariant() switch
            {
                "employee" => "Employee",
                "customer" => "Customer",
                "vehicle" => "Vehicle",
                "part" => "Part",
                "product listing" or "productlisting" or "listing" => "Product Listing",
                "tool" => "Tool",
                "bay" => "Bay",
                _ => string.Empty
            };
        }
    }

    public readonly record struct PermanentDeletionResult(bool Success, string Message);
}
