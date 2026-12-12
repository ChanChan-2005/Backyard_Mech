using Backyard_Mech.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Backyard_Mech.Services;

namespace Backyard_Mech.Controllers;

public partial class OwnerController
{
    private DateTime GarageNow() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, GarageZone());
    private DateTime GarageLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), GarageZone());
    private static string OwnerName(Customer c) => string.Join(" ", new[] { c.FirstName, c.MiddleName, c.LastName }.Where(x => !string.IsNullOrWhiteSpace(x)));
    private static string StaffName(EmployeeProfile e) => NormalizeText($"{e.FirstName} {e.LastName}".Trim(), e.Email ?? "Employee");
    private Task<bool> IntakePermission(string module, string action) => _permissionService.HasPermissionAsync(HttpContext.Session.GetString("UserRole"), module, action);
    private async Task<string> VehicleStamp(Vehicle v) => MasterStamp(new { Vehicle = v,
        LastReadingId = await _dbContext.VehicleOdometerHistories.Where(x => x.VehicleId == v.VehicleId).MaxAsync(x => (int?)x.VehicleOdometerHistoryId),
        Owners = await _dbContext.VehicleOwnerships.AsNoTracking().Where(x => x.VehicleId == v.VehicleId).OrderBy(x => x.VehicleOwnershipId).ToListAsync() });
    private async Task<string> AppointmentStamp(Appointment a) => MasterStamp(new { Appointment = a, Services = await _dbContext.AppointmentServices.AsNoTracking().Where(x => x.AppointmentId == a.AppointmentId).OrderBy(x => x.AppointmentServiceId).ToListAsync() });

    public async Task<IActionResult> VehicleHistory(int? id = null, int? customerId = null, string? openAction = null)
    {
        var vehicles = _dbContext.Vehicles.AsNoTracking().Where(x => !x.IsDeleted);
        if (customerId.HasValue) vehicles = vehicles.Where(v => _dbContext.VehicleOwnerships.Any(o => o.VehicleId == v.VehicleId && o.CustomerId == customerId));
        if (id.HasValue) vehicles = vehicles.Where(v => v.VehicleId == id.Value);
        var page = new VehicleHistoryPage { Vehicles = await vehicles.OrderBy(x => x.LicensePlate).ToListAsync(), CustomerId = customerId,
            Customers = await _dbContext.Customers.AsNoTracking().Where(x => x.IsActive && !x.IsArchived && !x.IsDeleted).OrderBy(x => x.FirstName).ToListAsync(),
            CanCreate = await IntakePermission("Vehicles", "Create"), CanEdit = await IntakePermission("Vehicles", "Edit"),
            CanDelete = await IntakePermission("Vehicles", "Delete") };
        if (customerId.HasValue)
        {
            var customer = await _dbContext.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.CustomerId == customerId.Value && !x.IsDeleted);
            if (customer is null) return NotFound();
            page.CustomerName = OwnerName(customer);
        }
        if (!id.HasValue && page.CanCreate && openAction == "register-vehicle")
            page.OpenAction = openAction;
        if (id.HasValue)
        {
            page.Selected = page.Vehicles.FirstOrDefault();
            if (page.Selected is null) return NotFound();
            page.Expected = await VehicleStamp(page.Selected);
            if (page.CanEdit && !page.Selected.IsArchived && openAction is "edit-vehicle" or "transfer-owner" or "record-mileage")
                page.OpenAction = openAction;
            page.Owners = await _dbContext.VehicleOwnerships.AsNoTracking().Where(x => x.VehicleId == id).OrderByDescending(x => x.OwnershipStartUtc).ToListAsync();
            page.Readings = await _dbContext.VehicleOdometerHistories.AsNoTracking().Where(x => x.VehicleId == id).OrderByDescending(x => x.RecordedUtc).ToListAsync();
        }
        return View("~/Views/Owner/Customers/VehicleHistory.cshtml", page);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ArchiveVehicle(RecordActionFormModel form)
    {
        var vehicle = await _dbContext.Vehicles.FindAsync(form.RecordId);
        if (vehicle is not null && !vehicle.IsDeleted)
        {
            vehicle.IsArchived = true; vehicle.ArchivedUtc = DateTime.UtcNow;
            vehicle.ArchiveReason = string.IsNullOrWhiteSpace(form.Reason) ? "Archived by staff" : form.Reason.Trim();
            await _dbContext.SaveChangesAsync();
        }
        TempData["OwnerMessage"] = "Vehicle archived; history was preserved.";
        return RedirectToAction(nameof(VehicleHistory));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SoftDeleteVehicle(RecordActionFormModel form)
    {
        var vehicle = await _dbContext.Vehicles.FindAsync(form.RecordId);
        if (vehicle is not null && !vehicle.IsDeleted)
        {
            vehicle.IsDeleted = true; vehicle.IsArchived = false;
            vehicle.DeletedUtc = DateTime.UtcNow; vehicle.ArchivedUtc = null;
            vehicle.DeleteReason = string.IsNullOrWhiteSpace(form.Reason) ? "Soft deleted by staff" : form.Reason.Trim();
            await _dbContext.SaveChangesAsync();
        }
        TempData["OwnerMessage"] = "Vehicle moved to records disposition; history was preserved.";
        return RedirectToAction(nameof(VehicleHistory));
    }

    private Task<IActionResult> RegisterVehicle(VehicleFormModel f) => SaveWorkflow(async () => {
        var customer = await ActiveIntakeCustomer(f.CustomerId);
        Require(!VehicleInputRules.Validate(f.Make, f.Model, f.Year, f.Color, f.LicensePlate, f.VIN, f.Odometer).Any(), "Check the vehicle details and try again.");
        var vin = VehicleInputRules.NormalizeVin(f.VIN); var plate = VehicleInputRules.NormalizePlate(f.LicensePlate);
        Require(!await _dbContext.Vehicles.AnyAsync(x => x.VIN == vin), "This VIN is already registered, including archived records. Find the existing vehicle instead.");
        var vehicle = new Vehicle { VIN = vin, LicensePlate = plate, Make = f.Make.Trim(), Model = f.Model.Trim(), Year = f.ParsedYear, Color = Clean(f.Color), OwnerFullName = OwnerName(customer), CreatedUtc = DateTime.UtcNow };
        _dbContext.Vehicles.Add(vehicle); await _dbContext.SaveChangesAsync();
        AddOwnership(vehicle, customer, DateTime.UtcNow);
        if (f.Odometer.HasValue) await AppendOdometer(vehicle, f.Odometer.Value);
        WorkflowAudit("Vehicle", vehicle.VehicleId, "Register", new { vehicle.VIN, vehicle.LicensePlate, vehicle.OwnerFullName });
        return RedirectToAction(nameof(VehicleHistory), new { id = vehicle.VehicleId });
    }, nameof(VehicleHistory));

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(16384)]
    public Task<IActionResult> UpdateVehicle(UpdateVehicleForm f) => SaveWorkflow(async () => {
        var vehicle = await ActiveIntakeVehicle(f.VehicleId);
        Require(await VehicleStamp(vehicle) == f.Expected, "Vehicle changed. Refresh before saving.");
        Require(!VehicleInputRules.Validate(f.Make, f.Model, f.Year, f.Color, f.LicensePlate, f.VIN, null, validateVin: false).Any(), "Check the vehicle details and try again.");
        var vin = VehicleInputRules.NormalizeVin(f.VIN);
        var plate = VehicleInputRules.NormalizePlate(f.LicensePlate);
        // Existing nonstandard VINs can remain on their original record; any correction must be a valid VIN.
        Require(vin == vehicle.VIN || VehicleInputRules.ValidVin(vin), "A changed VIN must be a valid 17-character VIN with the correct check digit.");
        Require(!await _dbContext.Vehicles.AnyAsync(x => x.VehicleId != vehicle.VehicleId && x.VIN == vin),
            "This VIN is already registered to another vehicle.");
        var before = new { vehicle.VIN, vehicle.LicensePlate, vehicle.Make, vehicle.Model, vehicle.Year, vehicle.Color };
        vehicle.VIN = vin;
        vehicle.LicensePlate = plate;
        vehicle.Make = f.Make.Trim();
        vehicle.Model = f.Model.Trim();
        vehicle.Year = f.ParsedYear;
        vehicle.Color = Clean(f.Color);
        await _dbContext.SaveChangesAsync();
        WorkflowAudit("Vehicle", vehicle.VehicleId, "Edit", new { Before = before, After = new { vehicle.VIN, vehicle.LicensePlate, vehicle.Make, vehicle.Model, vehicle.Year, vehicle.Color } });
        return RedirectToAction(nameof(VehicleHistory), new { id = vehicle.VehicleId });
    }, nameof(VehicleHistory), new { id = f.VehicleId });

    private async Task<Customer> ActiveIntakeCustomer(int id)
    {
        var row = await _dbContext.Customers.FirstOrDefaultAsync(x => x.CustomerId == id && x.IsActive && !x.IsArchived && !x.IsDeleted);
        Require(row is not null, "Choose an active customer."); return row;
    }
    private async Task<Vehicle> ActiveIntakeVehicle(int id)
    {
        var row = await _dbContext.Vehicles.FirstOrDefaultAsync(x => x.VehicleId == id && !x.IsArchived && !x.IsDeleted);
        Require(row is not null, "Choose an active vehicle."); return row;
    }
    private void AddOwnership(Vehicle v, Customer c, DateTime now) => _dbContext.VehicleOwnerships.Add(new VehicleOwnership {
        VehicleId = v.VehicleId, CustomerId = c.CustomerId, OwnerFirstName = c.FirstName, OwnerMiddleName = c.MiddleName, OwnerLastName = c.LastName, OwnershipStartUtc = now });

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> TransferVehicleOwnership(TransferVehicleForm f) => SaveWorkflow(async () => {
        var v = await ActiveIntakeVehicle(f.VehicleId);
        Require(await VehicleStamp(v) == f.Expected, "Vehicle ownership changed. Refresh before saving.");
        Require(f.AuthorityVerified, "Verify the customer's authority to transfer ownership first.");
        var customer = await ActiveIntakeCustomer(f.CustomerId);
        var owners = await _dbContext.VehicleOwnerships.Where(x => x.VehicleId == f.VehicleId && x.OwnershipEndUtc == null).ToListAsync();
        Require(!owners.Any(x => x.CustomerId == customer.CustomerId), "This customer is already the current owner.");
        Require(!await _dbContext.Appointments.AnyAsync(x => x.VehicleId == f.VehicleId && x.AppointmentStatus != "Cancelled" && x.AppointmentStatus != "Completed" && x.AppointmentStatus != "No Show"), "Complete or cancel open appointments and repair visits before transferring ownership.");
        Require(!await _dbContext.WorkOrders.AnyAsync(w => w.WorkOrderStatus != "Cancelled" && w.WorkOrderStatus != "Completed" && w.WorkOrderStatus != "Picked Up" &&
            _dbContext.Appointments.Any(a => a.AppointmentId == w.AppointmentId && a.VehicleId == f.VehicleId)), "Close the vehicle's work orders before transferring ownership.");
        var now = DateTime.UtcNow;
        foreach (var owner in owners) owner.OwnershipEndUtc = now;
        AddOwnership(v, customer, now); v.OwnerFullName = OwnerName(customer);
        WorkflowAudit("Vehicle", v.VehicleId, "Ownership transfer", new { PreviousOwners = owners, NewOwner = v.OwnerFullName, f.Reason, f.AuthorityVerified });
        return RedirectToAction(nameof(VehicleHistory), new { id = v.VehicleId });
    }, nameof(VehicleHistory), new { id = f.VehicleId });

    private async Task AppendOdometer(Vehicle v, int value, int? appointmentId = null, string? correctionReason = null)
    {
        var previous = v.Odometer ?? await _dbContext.VehicleOdometerHistories.Where(x => x.VehicleId == v.VehicleId)
            .OrderByDescending(x => x.VehicleOdometerHistoryId).Select(x => x.Odometer).FirstOrDefaultAsync() ?? 0;
        var isCorrection = value < previous;
        Require(value is >= 0 and <= 9999999, "Odometer must be 0 to 9,999,999 kilometres.");
        Require(!isCorrection || (!string.IsNullOrWhiteSpace(correctionReason) && correctionReason.Trim().Length >= 10),
            "A lower odometer reading requires an authorized correction and a reason of at least 10 characters.");
        v.Odometer = value;
        _dbContext.VehicleOdometerHistories.Add(new VehicleOdometerHistory { VehicleId = v.VehicleId, AppointmentId = appointmentId, Odometer = value,
            IsCorrection = isCorrection, CorrectionReason = isCorrection ? correctionReason!.Trim() : null,
            RecordedUtc = DateTime.UtcNow, RecordedByUserId = HttpContext.Session.GetString("UserId"), RecordedByName = HttpContext.Session.GetString("UserName") });
        WorkflowAudit("Vehicle", v.VehicleId, isCorrection ? "Odometer corrected" : "Odometer recorded",
            new { Previous = previous, Odometer = value, AppointmentId = appointmentId, CorrectionReason = isCorrection ? correctionReason : null });
    }
    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> RecordVehicleOdometer(RecordOdometerForm f) => SaveWorkflow(async () => {
        var v = await ActiveIntakeVehicle(f.VehicleId); Require(await VehicleStamp(v) == f.Expected, "Vehicle changed. Refresh before recording mileage.");
        var previous = v.Odometer ?? 0;
        if (f.Odometer!.Value < previous)
            Require(f.AuthorityVerified && !string.IsNullOrWhiteSpace(f.CorrectionReason) && f.CorrectionReason.Trim().Length >= 10,
                "Verify authority and enter a correction reason of at least 10 characters.");
        await AppendOdometer(v, f.Odometer.Value, correctionReason: f.Odometer.Value < previous ? f.CorrectionReason : null);
        return RedirectToAction(nameof(VehicleHistory), new { id = v.VehicleId });
    }, nameof(VehicleHistory), new { id = f.VehicleId });

    private async Task<bool> HasRepairScope(int id) => await _dbContext.Inspections.AnyAsync(x => x.AppointmentId == id)
        || await _dbContext.Estimates.AnyAsync(x => x.AppointmentId == id)
        || await _dbContext.WorkOrders.AnyAsync(x => x.AppointmentId == id && x.WorkOrderStatus != "Cancelled");
    private void IntakeHistory(Appointment a, string note)
    {
        _dbContext.QueueStatusHistories.Add(new QueueStatusHistory { AppointmentId = a.AppointmentId, QueueStatus = a.AppointmentStatus,
            ChangedUtc = DateTime.UtcNow, ChangedByUserId = HttpContext.Session.GetString("UserId"), ChangedByName = HttpContext.Session.GetString("UserName"), Notes = note });
        WorkflowAudit("Appointment", a.AppointmentId, note, new { a.CustomerName, a.VehicleId, a.AppointmentStatus, a.ScheduledStart, a.ScheduledEnd });
    }
    private async Task<IActionResult> IntakeAppointments(string view, string? notification = null)
    {
        var page = new IntakeAppointmentsPage { Today = GarageNow().Date, View = view == "calendar" ? "calendar" : "list",
            CanCreate = await IntakePermission("Appointments", "Create"), CanEdit = await IntakePermission("Appointments", "Edit"), CanCancel = await IntakePermission("Appointments", "Edit"),
            CanInspect = await IntakePermission("Inspections", "Create"),
            Customers = await _dbContext.Customers.AsNoTracking().Where(x => x.IsActive && !x.IsArchived && !x.IsDeleted).OrderBy(x => x.FirstName).ToListAsync(),
            Bays = await _dbContext.Bays.AsNoTracking().Where(x => x.IsActive && !x.IsArchived && !x.IsDeleted).OrderBy(x => x.BayNumber).ToListAsync(),
            Employees = await ActiveMechanicsAsync(),
            Services = await _dbContext.Services.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.ServiceName).ToListAsync(),
            ServiceCategories = await _dbContext.ServiceCategories.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.CategoryName).ToListAsync() };
        var vehicles = await _dbContext.Vehicles.AsNoTracking().ToDictionaryAsync(x => x.VehicleId);
        var highestReadings = await _dbContext.VehicleOdometerHistories.AsNoTracking()
            .Where(x => x.VehicleId.HasValue && x.Odometer.HasValue)
            .GroupBy(x => x.VehicleId!.Value)
            .Select(group => new { VehicleId = group.Key, Odometer = group.Max(x => x.Odometer!.Value) })
            .ToDictionaryAsync(x => x.VehicleId, x => x.Odometer);
        var owners = await _dbContext.VehicleOwnerships.AsNoTracking().Where(x => x.OwnershipEndUtc == null && (x.OwnershipStartUtc == null || x.OwnershipStartUtc <= DateTime.UtcNow)).ToListAsync();
        page.Vehicles = owners.Where(x => x.CustomerId.HasValue && vehicles.TryGetValue(x.VehicleId ?? 0, out var v) && !v.IsArchived && !v.IsDeleted)
            .Select(x => new AppointmentVehicleOption { VehicleId = x.VehicleId!.Value, CustomerId = x.CustomerId!.Value,
                MinimumOdometer = vehicles[x.VehicleId.Value].Odometer ?? highestReadings.GetValueOrDefault(x.VehicleId.Value),
                Label = $"{BuildVehicleName(vehicles[x.VehicleId.Value])} - {vehicles[x.VehicleId.Value].LicensePlate}" }).ToList();
        var rows = await _dbContext.Appointments.AsNoTracking().OrderByDescending(x => x.ScheduledStart).ToListAsync();
        ViewData["UpcomingNotificationFocus"] = string.Equals(notification, "upcoming", StringComparison.OrdinalIgnoreCase);
        var rowIds = rows.Select(x => x.AppointmentId).ToArray();
        var initialInspections = await _dbContext.Inspections.AsNoTracking().Where(x => rowIds.Contains(x.AppointmentId ?? 0))
            .OrderByDescending(x => x.CompletedUtc).ToListAsync();
        var inspectionsByAppointment = initialInspections.Where(x => x.AppointmentId.HasValue).GroupBy(x => x.AppointmentId!.Value).ToDictionary(x => x.Key, x => x.ToList());
        var initialInspectionIds = initialInspections.Select(x => x.InspectionId).ToArray();
        var inspectionMedia = await _dbContext.InspectionMedia.AsNoTracking().Where(x => initialInspectionIds.Contains(x.InspectionId ?? 0)).ToListAsync();
        var mediaByAppointment = inspectionMedia.GroupBy(x => initialInspections.First(i => i.InspectionId == x.InspectionId).AppointmentId ?? 0)
            .ToDictionary(x => x.Key, x => x.ToList());
        var servicesByAppointment = await _dbContext.AppointmentServices.AsNoTracking().Where(x => rowIds.Contains(x.AppointmentId ?? 0))
            .OrderBy(x => x.CreatedUtc).ToListAsync();
        var serviceGroups = servicesByAppointment.GroupBy(x => x.AppointmentId ?? 0).ToDictionary(x => x.Key, x => x.ToList());
        var scopedIds = (await _dbContext.Inspections.AsNoTracking().Where(x => rowIds.Contains(x.AppointmentId ?? 0)).Select(x => x.AppointmentId!.Value).Distinct().ToListAsync())
            .Concat(await _dbContext.Estimates.AsNoTracking().Where(x => rowIds.Contains(x.AppointmentId ?? 0)).Select(x => x.AppointmentId!.Value).Distinct().ToListAsync())
            .Concat(await _dbContext.WorkOrders.AsNoTracking().Where(x => rowIds.Contains(x.AppointmentId ?? 0) && x.WorkOrderStatus != "Cancelled").Select(x => x.AppointmentId!.Value).Distinct().ToListAsync()).ToHashSet();
        foreach (var a in rows)
        {
            var services = serviceGroups.GetValueOrDefault(a.AppointmentId) ?? new();
            var f = new AppointmentFormModel { AppointmentId = a.AppointmentId, Expected = MasterStamp(new { Appointment = a, Services = services }), CustomerId = a.CustomerId ?? 0, VehicleId = a.VehicleId ?? 0,
                BayId = a.BayId, ScheduledDate = a.ScheduledStart?.Date ?? page.Today, StartTime = a.ScheduledStart?.TimeOfDay ?? TimeSpan.Zero, EndTime = a.ScheduledEnd?.TimeOfDay ?? TimeSpan.Zero,
                AssignedEmployeeProfileId = page.Employees.FirstOrDefault(x => !string.IsNullOrEmpty(x.UserId) && x.UserId == a.AssignedMechanicUserId || StaffName(x) == a.AssignedMechanicName)?.EmployeeProfileId,
                ServiceIds = services.Where(x => x.ServiceId.HasValue).Select(x => x.ServiceId!.Value).ToList(), Notes = a.Notes, AppointmentType = a.AppointmentType ?? "Scheduled", Odometer = vehicles.GetValueOrDefault(a.VehicleId ?? 0)?.Odometer };
            page.Rows.Add(new IntakeAppointment(a, f, BuildVehicleName(vehicles.GetValueOrDefault(a.VehicleId ?? 0)), string.Join(", ", services.Select(x => x.ServiceName)),
                a.AppointmentStatus == "Scheduled" && !a.CheckedInUtc.HasValue && !scopedIds.Contains(a.AppointmentId))
                { Inspections = inspectionsByAppointment.GetValueOrDefault(a.AppointmentId) ?? new(), Media = mediaByAppointment.GetValueOrDefault(a.AppointmentId) ?? new() });
        }
        return View("~/Views/Owner/Appointments/Appointments.cshtml", page);
    }

    [HttpGet]
    public async Task<IActionResult> AppointmentMechanicAvailability(DateTime scheduledDate, TimeSpan startTime, TimeSpan endTime, int? appointmentId = null, bool isWalkIn = false)
    {
        if (!isWalkIn && (scheduledDate == default || startTime < TimeSpan.Zero || startTime >= TimeSpan.FromDays(1) || endTime < TimeSpan.Zero || endTime >= TimeSpan.FromDays(1)))
            return Json(new { unavailable = Array.Empty<object>() });

        var start = isWalkIn ? GarageNow() : scheduledDate.Date.Add(startTime);
        var end = isWalkIn ? start.AddHours(1) : scheduledDate.Date.Add(endTime);
        var unavailable = new List<object>();
        foreach (var employee in await ActiveMechanicsAsync())
        {
            var error = await ScheduleError(start, end, null, new[] { employee }, appointmentId);
            if (error is not null) unavailable.Add(new { id = employee.EmployeeProfileId, reason = error });
        }
        return Json(new { unavailable });
    }

    private Task<IActionResult> SaveIntakeAppointment(AppointmentFormModel f, bool creating) => SaveWorkflow(async () => {
        var a = creating ? new Appointment() : await _dbContext.Appointments.FindAsync(f.AppointmentId);
        Require(a is not null, "Appointment not found.");
        if (!creating) {
            Require(await AppointmentStamp(a) == f.Expected, "Appointment changed. Refresh before saving.");
            Require(a.AppointmentStatus == "Scheduled" && !a.CheckedInUtc.HasValue && !await HasRepairScope(a.AppointmentId), "Only scheduled appointments without repair records can be edited.");
            Require(!f.IsWalkIn, "Use Check In to record the customer's arrival.");
        }
        var now = GarageNow();
        if (creating && f.IsWalkIn) { f.ScheduledDate = now.Date; f.StartTime = now.TimeOfDay; f.EndTime = now.AddHours(1).TimeOfDay; }
        Require(f.ScheduledDate != default && f.StartTime >= TimeSpan.Zero && f.StartTime < TimeSpan.FromDays(1) && f.EndTime >= TimeSpan.Zero && f.EndTime < TimeSpan.FromDays(1), "Enter a valid date and time.");
        var start = f.ScheduledDate.Date.Add(f.StartTime); var end = f.IsWalkIn ? start.AddHours(1) : f.ScheduledDate.Date.Add(f.EndTime);
        Require(f.IsWalkIn || start >= now, "Appointment start time must be in the future. Choose a later time.");
        var references = await LoadAppointmentReferencesAsync(f); Require(references.Error is null, references.Error ?? "Invalid appointment references.");
        var conflict = await ValidateAppointmentScheduleAsync(f, start, end, references.Employee); Require(conflict is null, conflict ?? "Schedule conflict.");
        var ids = f.ServiceIds.Distinct().ToList();
        Require(f.IsWalkIn ? ids.Count <= 30 : ids.Count is > 0 and <= 30,
            f.IsWalkIn ? "Select up to 30 requested services." : "Select at least one requested service (up to 30).");
        var services = await _dbContext.Services.Where(x => ids.Contains(x.ServiceId) && x.IsActive).ToListAsync(); Require(services.Count == ids.Count, "Choose active services from the catalog.");
        if (!creating) WorkflowAudit("Appointment", a.AppointmentId, "Before edit", a);
        a.CustomerId = f.CustomerId; a.CustomerName = OwnerName(references.Customer!); a.VehicleId = f.VehicleId; a.BayId = f.BayId;
        a.AssignedMechanicUserId = references.Employee?.UserId; a.AssignedMechanicName = references.Employee is null ? null : StaffName(references.Employee);
        a.PreferredMechanicUserId = null; a.PreferredMechanicName = null;
        a.ScheduledStart = start; a.ScheduledEnd = end; a.Notes = Clean(f.Notes);
        if (creating) {
            a.AppointmentType = f.IsWalkIn ? "Walk-in" : "Scheduled"; a.AppointmentStatus = "Scheduled"; a.CreatedUtc = DateTime.UtcNow;
            a.CreatedByUserId = HttpContext.Session.GetString("UserId"); a.CreatedByName = HttpContext.Session.GetString("UserName");
            _dbContext.Appointments.Add(a); await _dbContext.SaveChangesAsync();
        }
        else _dbContext.AppointmentServices.RemoveRange(await _dbContext.AppointmentServices.Where(x => x.AppointmentId == a.AppointmentId).ToListAsync());
        foreach (var s in services) _dbContext.AppointmentServices.Add(new AppointmentService { AppointmentId = a.AppointmentId, ServiceId = s.ServiceId, ServiceName = s.ServiceName, CreatedUtc = DateTime.UtcNow });
        if (creating && f.IsWalkIn) await RecordIntakeArrival(a, references.Vehicle!, f.Odometer);
        else IntakeHistory(a, creating ? "Appointment created" : "Appointment updated");
        return RedirectToAction(nameof(Appointments), new { view = f.ViewMode });
    }, nameof(Appointments), new { view = f.ViewMode });

    private async Task RecordIntakeArrival(Appointment a, Vehicle v, int? odometer)
    {
        Require(odometer.HasValue, "Record the odometer reading at check-in.");
        await AppendOdometer(v, odometer.Value, a.AppointmentId);
        a.CheckedInUtc = DateTime.UtcNow; a.CheckedInByUserId = HttpContext.Session.GetString("UserId"); a.CheckedInByName = HttpContext.Session.GetString("UserName");
        a.AppointmentStatus = "Arrived"; IntakeHistory(a, "Customer checked in");
    }
    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> CheckInAppointment(CheckInAppointmentForm f) => SaveWorkflow(async () => {
        var a = await _dbContext.Appointments.FindAsync(f.AppointmentId); Require(a is not null, "Appointment not found.");
        Require(await AppointmentStamp(a) == f.Expected, "Appointment changed. Refresh before checking in.");
        Require(a.AppointmentStatus == "Scheduled" && !a.CheckedInUtc.HasValue && !await HasRepairScope(a.AppointmentId), "Only a scheduled appointment can be checked in once.");
        Require(a.ScheduledStart?.Date == GarageNow().Date, "Check-in is available on the appointment date. Reschedule first if needed.");
        await ActiveIntakeCustomer(a.CustomerId ?? 0); var v = await ActiveIntakeVehicle(a.VehicleId ?? 0);
        Require(await _dbContext.VehicleOwnerships.AnyAsync(x => x.VehicleId == v.VehicleId && x.CustomerId == a.CustomerId && x.OwnershipEndUtc == null && (x.OwnershipStartUtc == null || x.OwnershipStartUtc <= DateTime.UtcNow)), "Verify the current vehicle owner before check-in.");
        var assigned = string.IsNullOrWhiteSpace(a.AssignedMechanicName) && string.IsNullOrWhiteSpace(a.AssignedMechanicUserId) ? null :
            await _dbContext.EmployeeProfiles.FirstOrDefaultAsync(x =>
                (!string.IsNullOrEmpty(a.AssignedMechanicUserId) && x.UserId == a.AssignedMechanicUserId) || (x.FirstName + " " + x.LastName) == a.AssignedMechanicName);
        Require((string.IsNullOrWhiteSpace(a.AssignedMechanicName) && string.IsNullOrWhiteSpace(a.AssignedMechanicUserId)) || await IsEligibleMechanicAsync(assigned), "The assigned mechanic is no longer available. Edit the appointment first.");
        Require(a.ScheduledStart.HasValue && a.ScheduledEnd.HasValue, "Reschedule this appointment with a valid start and end time.");
        var scheduleError = await ValidateAppointmentScheduleAsync(new AppointmentFormModel { AppointmentId = a.AppointmentId, VehicleId = v.VehicleId, BayId = a.BayId }, a.ScheduledStart.Value, a.ScheduledEnd.Value, assigned);
        Require(scheduleError is null, scheduleError ?? "Schedule conflict.");
        await RecordIntakeArrival(a, v, f.Odometer);
        return RedirectToAction(nameof(Appointments), new { view = "list" });
    }, nameof(Appointments));

    private Task<IActionResult> CancelIntakeAppointment(CancelAppointmentFormModel f) => SaveWorkflow(async () => {
        var a = await _dbContext.Appointments.FindAsync(f.AppointmentId); Require(a is not null, "Appointment not found.");
        Require(await AppointmentStamp(a) == f.Expected, "Appointment changed. Refresh before cancelling.");
        Require(a.AppointmentStatus == "Scheduled" && !a.CheckedInUtc.HasValue && !await HasRepairScope(a.AppointmentId), "Only scheduled appointments without repair records can be cancelled here.");
        a.AppointmentStatus = "Cancelled"; IntakeHistory(a, $"Appointment cancelled: {f.Reason!.Trim()}");
        return RedirectToAction(nameof(Appointments), new { view = f.ViewMode });
    }, nameof(Appointments));
}
