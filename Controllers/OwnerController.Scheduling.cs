using Backyard_Mech.Models;
using Microsoft.EntityFrameworkCore;

namespace Backyard_Mech.Controllers;

public partial class OwnerController
{
    private async Task<string?> ScheduleError(DateTime start, DateTime end, int? bayId,
        IEnumerable<EmployeeProfile> employees, int? appointmentId = null, int? workOrderId = null)
    {
        if (end <= start || end - start > TimeSpan.FromDays(31)) return "Choose a valid schedule of at most 31 days.";
        var zone = GarageZone();
        start = DateTime.SpecifyKind(start, DateTimeKind.Unspecified);
        end = DateTime.SpecifyKind(end, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(start) || zone.IsInvalidTime(end))
            return "This time is skipped when the clocks move forward. Choose another start or end time.";
        if (zone.IsAmbiguousTime(start) || zone.IsAmbiguousTime(end))
            return "This time occurs twice when the clocks move back. Choose another start or end time.";
        var appointments = await _dbContext.Appointments.Where(x => x.AppointmentId != (appointmentId ?? 0) &&
            x.AppointmentStatus != "Cancelled" && x.AppointmentStatus != "No Show" && x.AppointmentStatus != "Completed" &&
            x.ScheduledStart < end && x.ScheduledEnd > start).ToListAsync();
        var orders = await _dbContext.WorkOrders.Where(x => x.WorkOrderId != (workOrderId ?? 0) &&
            x.WorkOrderStatus != "Cancelled" && x.WorkOrderStatus != "Completed" && x.WorkOrderStatus != "Ready for Pickup" && x.WorkOrderStatus != "Picked Up" &&
            x.ScheduledStart < end && x.ScheduledEnd > start).ToListAsync();
        if (bayId.HasValue)
        {
            if (!await _dbContext.Bays.AnyAsync(x => x.BayId == bayId && x.IsActive && !x.IsArchived && !x.IsDeleted)) return "Select an active bay.";
            if (appointments.Any(x => x.BayId == bayId) || orders.Any(x => x.BayId == bayId)) return "The bay is already booked during this time.";
            var today = GarageNow().Date;
            if (await _dbContext.BayMaintenanceSchedules.AnyAsync(x => x.BayId == bayId && !x.IsCompleted &&
                x.StartDate < end && (x.StartDate <= today || x.EstimatedReturnDate >= start.Date)))
                return "The bay is under maintenance during this time.";
        }
        var orderIds = orders.Select(x => x.WorkOrderId).ToArray();
        var assignments = await _dbContext.WorkOrderAssignments.Where(x => orderIds.Contains(x.WorkOrderId ?? 0)).ToListAsync();
        var utcStart = TimeZoneInfo.ConvertTimeToUtc(start, zone);
        var utcEnd = TimeZoneInfo.ConvertTimeToUtc(end, zone);
        foreach (var employee in employees.DistinctBy(x => x.EmployeeProfileId))
        {
            var name = BuildEmployeeName(employee);
            bool Matches(string? id, string? n) => (!string.IsNullOrWhiteSpace(employee.UserId) && id == employee.UserId) || n == name;
            if (appointments.Any(x => Matches(x.AssignedMechanicUserId, x.AssignedMechanicName)) || assignments.Any(x => Matches(x.MechanicUserId, x.MechanicName)))
                return $"{name} is already booked during this time.";
            var exceptions = await _dbContext.EmployeeAvailabilityExceptions.Where(x => x.EmployeeProfileId == employee.EmployeeProfileId && x.StartUtc < utcEnd && x.EndUtc > utcStart).ToListAsync();
            if (exceptions.Any(x => !x.IsAvailable)) return $"{name} has an absence during this time.";
            var shifts = await _dbContext.EmployeeAvailabilities.Where(x => x.EmployeeProfileId == employee.EmployeeProfileId && x.IsAvailable).ToListAsync();
            var intervals = new List<(DateTime Start, DateTime End)>();
            for (var day = start.Date.AddDays(-1); day < end; day = day.AddDays(1))
                foreach (var shift in shifts.Where(x => x.DayOfWeek == (int)day.DayOfWeek && x.StartTime.HasValue && x.EndTime.HasValue))
                {
                    var a = day.Add(shift.StartTime!.Value.ToTimeSpan());
                    var b = day.Add(shift.EndTime!.Value.ToTimeSpan());
                    if (b <= a) b = b.AddDays(1);
                    if (shift.BreakStart.HasValue && shift.BreakEnd.HasValue)
                    {
                        var breakStart = day.Add(shift.BreakStart.Value.ToTimeSpan());
                        var breakEnd = day.Add(shift.BreakEnd.Value.ToTimeSpan());
                        if (breakEnd <= breakStart) breakEnd = breakEnd.AddDays(1);
                        if (breakStart > a) intervals.Add((a, breakStart));
                        if (breakEnd < b) intervals.Add((breakEnd, b));
                    }
                    else
                    {
                        intervals.Add((a, b));
                    }
                }
            foreach (var exception in exceptions.Where(x => x.IsAvailable && x.StartUtc.HasValue && x.EndUtc.HasValue))
                intervals.Add((TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(exception.StartUtc!.Value, DateTimeKind.Utc), zone),
                    TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(exception.EndUtc!.Value, DateTimeKind.Utc), zone)));
            var covered = start;
            foreach (var interval in intervals.OrderBy(x => x.Start))
                if (interval.Start <= covered && interval.End > covered) covered = interval.End;
            if (covered < end) return $"{name} is outside working hours. Set an available shift before assigning this schedule.";
        }
        return null;
    }
}
