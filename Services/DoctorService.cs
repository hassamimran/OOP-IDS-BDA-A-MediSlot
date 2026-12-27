using MediSlot.Data;
using MediSlot.Models;
using MediSlot.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Services;

public class DoctorService
{
    private const int PageSize = 6;
    private readonly AppDbContext _db;
    public DoctorService(AppDbContext db) => _db = db;

    // patients only ever see doctors that the admin approved and whose account is active
    public IQueryable<Doctor> Listed() => _db.Doctors
        .Where(d => d.Status == VerificationStatus.Verified && (d.User == null || d.User.IsActive));

    public async Task<DoctorListVm> SearchAsync(DoctorFilter f)
    {
        f.Q = f.Q?.Trim();
        if (f.Q is { Length: > 100 }) f.Q = f.Q[..100];
        var now = DateTime.Now;
        var q = Listed().Include(d => d.Hospital).Include(d => d.Specialty).Include(d => d.Locations).ThenInclude(l => l.Hospital).AsQueryable();

        // one search box: doctor name, specialty, hospital or illness (expertise)
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var like = $"%{f.Q.Trim()}%";
            q = q.Where(d => EF.Functions.Like(d.FullName, like)
                          || EF.Functions.Like(d.Specialty.Name, like)
                          || d.Locations.Any(l => l.IsActive && EF.Functions.Like(l.Hospital.Name, like))
                          || EF.Functions.Like(d.Expertise, like));
        }
        if (f.SpecialtyId.HasValue) { var sid = f.SpecialtyId.Value; q = q.Where(d => d.SpecialtyId == sid); }
        if (f.HospitalId.HasValue) { var hid = f.HospitalId.Value; q = q.Where(d => d.Locations.Any(l => l.IsActive && l.HospitalId == hid)); }
        if (f.AvailableToday)
        {
            var tomorrow = now.Date.AddDays(1);
            q = q.Where(d => d.Slots.Any(s => !s.IsBooked && s.StartTime > now && s.StartTime < tomorrow && s.Location.IsActive));
        }

        q = f.Sort switch
        {
            "fee_low" => q.OrderBy(d => d.Fee),
            "fee_high" => q.OrderByDescending(d => d.Fee),
            "experience" => q.OrderByDescending(d => d.ExperienceYears),
            _ => q.OrderByDescending(d => d.Rating).ThenByDescending(d => d.ReviewCount)
        };

        var total = await q.CountAsync();
        f.Page = Math.Max(1, f.Page);
        var doctors = await q.Skip((f.Page - 1) * PageSize).Take(PageSize).ToListAsync();

        // next free slots for the doctors on this page
        var ids = doctors.Select(d => d.Id).ToList();
        var free = await _db.Slots
            .Where(s => ids.Contains(s.DoctorId) && !s.IsBooked && s.StartTime > now && s.Location.IsActive)
            .OrderBy(s => s.StartTime)
            .Select(s => new { s.Id, s.DoctorId, s.StartTime, Place = s.Location.Hospital.Name })
            .ToListAsync();

        // filter drop-downs only list places that really have a visible doctor
        var places = _db.Hospitals.Where(h => h.IsApproved && h.Locations.Any(l => l.IsActive && l.Doctor.Status == VerificationStatus.Verified));

        return new DoctorListVm
        {
            Filter = f,
            Total = total,
            Pages = (int)Math.Ceiling(total / (double)PageSize),
            Doctors = doctors.Select(d => new DoctorCardVm
            {
                Doctor = d,
                NextSlots = free.Where(s => s.DoctorId == d.Id).Take(2).Select(s => new SlotChip(s.Id, s.StartTime, s.Place)).ToList()
            }).ToList(),
            Specialties = await _db.Specialties.OrderBy(s => s.Name).ToListAsync(),
            Hospitals = await places.OrderBy(h => h.Name).ToListAsync()
        };
    }

    // locationId: which hospital / clinic the patient is looking at. A chosen slot decides it too.
    public async Task<DoctorDetailsVm?> GetDetailsAsync(int id, DateTime? date, int? slotId, int? locationId = null)
    {
        var doctor = await Listed().Include(d => d.Hospital).Include(d => d.Specialty)
            .FirstOrDefaultAsync(d => d.Id == id);
        if (doctor == null) return null;

        var locations = await _db.DoctorLocations.Include(l => l.Hospital)
            .Where(l => l.DoctorId == id && l.IsActive && l.Hospital.IsApproved).OrderBy(l => l.Id).ToListAsync();
        if (locations.Count == 0) return null;

        var now = DateTime.Now;
        var today = now.Date;
        var end = today.AddDays(ScheduleService.WindowDays);

        var all = await _db.Slots
            .Where(s => s.DoctorId == id && s.StartTime > now && s.StartTime < end && s.Location.IsActive)
            .OrderBy(s => s.StartTime).ToListAsync();

        // which location is shown: the picked slot's, else the requested one, else the first with a free slot
        var pickedAny = slotId.HasValue ? all.FirstOrDefault(s => s.Id == slotId.Value && !s.IsBooked) : null;
        var locId = pickedAny?.DoctorLocationId
                    ?? (locationId.HasValue && locations.Any(l => l.Id == locationId.Value) ? locationId.Value : (int?)null)
                    ?? all.Where(s => !s.IsBooked).Select(s => (int?)s.DoctorLocationId).FirstOrDefault(l => locations.Any(x => x.Id == l))
                    ?? locations[0].Id;
        if (locations.All(l => l.Id != locId)) locId = locations[0].Id;

        var upcoming = all.Where(s => s.DoctorLocationId == locId).ToList();
        var days = Enumerable.Range(0, ScheduleService.WindowDays).Select(i => today.AddDays(i))
            .Select(day => new DayOption { Date = day, FreeSlots = upcoming.Count(s => s.StartTime.Date == day && !s.IsBooked) })
            .ToList();

        var picked = pickedAny != null && pickedAny.DoctorLocationId == locId ? pickedAny : null;
        DateTime selected;
        if (picked != null) selected = picked.StartTime.Date;
        else if (date.HasValue && date.Value.Date >= today && date.Value.Date < end) selected = date.Value.Date;
        else selected = days.FirstOrDefault(x => x.FreeSlots > 0)?.Date ?? today;

        return new DoctorDetailsVm
        {
            Doctor = doctor,
            Locations = locations,
            SelectedLocationId = locId,
            SelectedDate = selected,
            Days = days,
            Slots = upcoming.Where(s => s.StartTime.Date == selected).ToList(),
            SelectedSlotId = picked?.Id,
            Reviews = await _db.Reviews.Include(r => r.Patient).Where(r => r.DoctorId == id)
                .OrderByDescending(r => r.CreatedAt).Take(6).ToListAsync()
        };
    }
}
