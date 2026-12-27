using MediSlot.Data;
using MediSlot.Models;
using MediSlot.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Services;

// Turns each doctor's weekly schedule (per hospital / clinic) into bookable slots for the next 7 days.
public class ScheduleService
{
    public const int WindowDays = 7;
    private readonly AppDbContext _db;
    public ScheduleService(AppDbContext db) => _db = db;

    public static readonly string[] DayNames = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };
    public static readonly int[] WeekOrder = { 1, 2, 3, 4, 5, 6, 0 };   // show Monday first

    // "Mon-Fri 10:00 AM - 02:00 PM" style lines for a location's weekly schedule
    public static List<string> Summarize(IEnumerable<ScheduleBlock> blocks)
    {
        string T(TimeSpan t) => DateTime.Today.Add(t).ToString("hh:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        var lines = new List<string>();
        foreach (var g in blocks.GroupBy(b => (b.StartTime, b.EndTime)).OrderBy(g => g.Key.StartTime))
        {
            var days = g.Select(b => Array.IndexOf(WeekOrder, b.Day)).OrderBy(i => i).ToList();
            var parts = new List<string>();
            for (var i = 0; i < days.Count;)
            {
                var j = i;
                while (j + 1 < days.Count && days[j + 1] == days[j] + 1) j++;
                string N(int k) => DayNames[WeekOrder[k]][..3];
                parts.Add(j - i >= 2 ? $"{N(days[i])}-{N(days[j])}" : string.Join(", ", days.Skip(i).Take(j - i + 1).Select(N)));
                i = j + 1;
            }
            lines.Add($"{string.Join(", ", parts)}  {T(g.Key.StartTime)} - {T(g.Key.EndTime)}");
        }
        return lines;
    }

    // Checks the rows of the schedule form. Returns the cleaned blocks, or an error message.
    public async Task<(List<ScheduleBlock>? Blocks, string? Error)> ValidateAsync(int doctorId, int? locationId, int slotMinutes, List<BlockInput> rows)
    {
        var blocks = new List<ScheduleBlock>();
        foreach (var r in rows)
        {
            if (r.Day < 0 || r.Day > 6) return (null, "Invalid day.");
            if (r.Start == null && r.End == null) continue;
            var day = DayNames[r.Day];
            if (r.Start == null || r.End == null) return (null, $"{day}: enter both a start and an end time (or leave both empty).");
            if (r.Start.Value < TimeSpan.Zero || r.End.Value > TimeSpan.FromHours(24) || r.Start.Value >= TimeSpan.FromHours(24)) return (null, $"{day}: invalid time.");
            if (r.End <= r.Start) return (null, $"{day}: the end time must be after the start time.");
            if (r.End - r.Start < TimeSpan.FromMinutes(slotMinutes)) return (null, $"{day}: a sitting must be at least {slotMinutes} minutes long (one appointment).");
            blocks.Add(new ScheduleBlock { Day = r.Day, StartTime = r.Start.Value, EndTime = r.End.Value });
        }

        // no overlaps inside this location
        foreach (var g in blocks.GroupBy(b => b.Day))
        {
            var list = g.OrderBy(b => b.StartTime).ToList();
            for (var i = 1; i < list.Count; i++)
                if (list[i].StartTime < list[i - 1].EndTime) return (null, $"{DayNames[g.Key]}: two sittings overlap.");
        }

        // a doctor cannot be in two places at once
        var others = await _db.ScheduleBlocks.Include(b => b.Location).ThenInclude(l => l.Hospital)
            .Where(b => b.Location.DoctorId == doctorId && b.Location.IsActive && b.DoctorLocationId != (locationId ?? -1)).ToListAsync();
        foreach (var b in blocks)
        {
            var clash = others.FirstOrDefault(o => o.Day == b.Day && o.StartTime < b.EndTime && o.EndTime > b.StartTime);
            if (clash != null) return (null, $"{DayNames[b.Day]}: this time overlaps your sitting at {clash.Location.Hospital.Name}.");
        }
        return (blocks, null);
    }

    // replaces the weekly schedule of a location and rebuilds its free slots
    public async Task SaveBlocksAsync(DoctorLocation loc, List<ScheduleBlock> blocks)
    {
        var old = await _db.ScheduleBlocks.Where(b => b.DoctorLocationId == loc.Id).ToListAsync();
        foreach (var o in old) _db.ScheduleBlocks.Remove(o);
        foreach (var b in blocks) { b.DoctorLocationId = loc.Id; _db.ScheduleBlocks.Add(b); }
        await _db.SaveChangesAsync();
        await GenerateAsync(loc.Id, replaceFree: true);
    }

    // first schedule for a newly approved doctor: Monday to Saturday 10:00 - 14:00 at their main hospital (they can change it in their profile)
    public async Task<DoctorLocation> CreateDefaultLocationAsync(Doctor d)
    {
        var existing = await _db.DoctorLocations.FirstOrDefaultAsync(l => l.DoctorId == d.Id && l.HospitalId == d.HospitalId);
        if (existing != null) return existing;
        var loc = new DoctorLocation { DoctorId = d.Id, HospitalId = d.HospitalId, SlotMinutes = d.SlotMinutes };
        _db.DoctorLocations.Add(loc);
        await _db.SaveChangesAsync();
        foreach (var day in new[] { 1, 2, 3, 4, 5, 6 })
            _db.ScheduleBlocks.Add(new ScheduleBlock { DoctorLocationId = loc.Id, Day = day, StartTime = TimeSpan.FromHours(10), EndTime = TimeSpan.FromHours(14) });
        await _db.SaveChangesAsync();
        await GenerateAsync(loc.Id, false);
        return loc;
    }

    // Builds slots for today + the next 6 days from the weekly schedule.
    // replaceFree = true (after the doctor edits the schedule): free slots that no longer fit the schedule are removed first.
    public async Task GenerateAsync(int locationId, bool replaceFree)
    {
        var loc = await _db.DoctorLocations.Include(l => l.Blocks).FirstOrDefaultAsync(l => l.Id == locationId);
        if (loc == null || !loc.IsActive) return;

        var now = DateTime.Now;
        var today = now.Date;
        var end = today.AddDays(WindowDays);
        var len = TimeSpan.FromMinutes(loc.SlotMinutes);

        // the times the schedule asks for
        var wanted = new List<(DateTime Start, DateTime End)>();
        for (var i = 0; i < WindowDays; i++)
        {
            var day = today.AddDays(i);
            foreach (var b in loc.Blocks.Where(b => b.Day == (int)day.DayOfWeek))
                for (var t = b.StartTime; t + len <= b.EndTime; t += len)
                    if (day + t > now) wanted.Add((day + t, day + t + len));
        }

        if (replaceFree)
        {
            var wantedStarts = wanted.Select(w => w.Start).ToHashSet();
            var free = await _db.Slots.Where(s => s.DoctorLocationId == loc.Id && !s.IsBooked && s.StartTime > now).ToListAsync();
            foreach (var s in free.Where(s => !wantedStarts.Contains(s.StartTime) || s.EndTime - s.StartTime != len))
            {
                // slots that already have an appointment record (e.g. an unpaid hold that expired) cannot be deleted: close them instead
                var hasHistory = await _db.Appointments.AnyAsync(a => a.SlotId == s.Id);
                if (hasHistory) s.IsBooked = true; else _db.Slots.Remove(s);
            }
            await _db.SaveChangesAsync();
        }

        var existing = await _db.Slots.Where(s => s.DoctorId == loc.DoctorId && s.StartTime >= today && s.StartTime < end.AddDays(1))
            .Select(s => new { s.StartTime, s.EndTime, s.DoctorLocationId }).ToListAsync();

        var add = new List<Slot>();
        foreach (var (start, stop) in wanted)
        {
            if (existing.Any(e => e.DoctorLocationId == loc.Id && e.StartTime == start && e.EndTime == stop)) continue;
            if (existing.Any(e => e.StartTime < stop && e.EndTime > start)) continue;       // never overlap another slot of this doctor
            if (add.Any(a => a.StartTime < stop && a.EndTime > start)) continue;
            add.Add(new Slot { DoctorId = loc.DoctorId, DoctorLocationId = loc.Id, StartTime = start, EndTime = stop, IsBooked = false });
        }
        if (add.Count > 0) { _db.Slots.AddRange(add); await _db.SaveChangesAsync(); }
    }

    // keeps the rolling 7-day window filled for every approved doctor (runs at start-up and every hour)
    public async Task ExtendAllAsync()
    {
        var ids = await _db.DoctorLocations.Where(l => l.IsActive && l.Doctor.Status == VerificationStatus.Verified).Select(l => l.Id).ToListAsync();
        foreach (var id in ids) await GenerateAsync(id, false);
    }

    // a removed location disappears from booking; its free future slots are cleared
    public async Task<(bool Ok, string Message)> RemoveLocationAsync(int doctorId, int locationId)
    {
        var loc = await _db.DoctorLocations.Include(l => l.Hospital).FirstOrDefaultAsync(l => l.Id == locationId && l.DoctorId == doctorId && l.IsActive);
        if (loc == null) return (false, "Location not found.");
        if (await _db.DoctorLocations.CountAsync(l => l.DoctorId == doctorId && l.IsActive) <= 1)
            return (false, "You need at least one practice location.");

        var now = DateTime.Now;
        var booked = await _db.Appointments.CountAsync(a => a.Slot.DoctorLocationId == locationId && a.Slot.StartTime > now
            && (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.PendingPayment || a.Status == AppointmentStatus.RescheduleNeeded));
        if (booked > 0) return (false, $"{booked} appointment(s) are still booked at {loc.Hospital.Name}. Complete or cancel them first.");

        var free = await _db.Slots.Where(s => s.DoctorLocationId == locationId && !s.IsBooked && s.StartTime > now).ToListAsync();
        foreach (var s in free)
        {
            if (await _db.Appointments.AnyAsync(a => a.SlotId == s.Id)) s.IsBooked = true; else _db.Slots.Remove(s);
        }
        loc.IsActive = false;
        await _db.SaveChangesAsync();
        return (true, $"{loc.Hospital.Name} was removed from your locations.");
    }
}
