using MediSlot.Data;
using MediSlot.Helpers;
using MediSlot.Models;
using MediSlot.Services;
using MediSlot.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Controllers;

[Authorize(Roles = "Doctor")]
public class DoctorPortalController : Controller
{
    private readonly AppDbContext _db;
    private readonly BookingService _booking;
    private readonly ScheduleService _schedule;

    public DoctorPortalController(AppDbContext db, BookingService booking, ScheduleService schedule)
    {
        _db = db;
        _booking = booking;
        _schedule = schedule;
    }

    // Only verified doctors have an account; this is a second safety check
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var uid = User.GetUserId();
        if (!await _db.Doctors.AnyAsync(d => d.UserId == uid && d.Status == VerificationStatus.Verified))
        {
            context.Result = Forbid();
            return;
        }
        await next();
    }

    private Task<Doctor?> Me() => _db.Doctors.Include(d => d.Hospital).Include(d => d.Specialty)
        .FirstOrDefaultAsync(d => d.UserId == User.GetUserId());

    private Task<List<Appointment>> MyAppointments(int doctorId) => _db.Appointments
        .Where(a => a.DoctorId == doctorId).Include(a => a.Patient).Include(a => a.Slot).ThenInclude(s => s.Location).ThenInclude(l => l.Hospital).ToListAsync();

    public async Task<IActionResult> Dashboard()
    {
        var me = await Me();
        if (me == null) return Forbid();
        var all = await MyAppointments(me.Id);
        var today = DateTime.Today;
        var todays = all.Where(a => (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.Completed) && a.Slot.StartTime.Date == today)
                        .OrderBy(a => a.Slot.StartTime).ToList();

        return View(new PortalDashboardVm
        {
            Doctor = me,
            Today = todays,
            TodayCount = todays.Count,
            PendingCount = all.Count(a => a.Status == AppointmentStatus.Confirmed),
            CompletedCount = all.Count(a => a.Status == AppointmentStatus.Completed),
            Week = Enumerable.Range(0, 7).Select(i => today.AddDays(i)).Select(day => (day.ToString("ddd d"), all.Count(a => a.Status == AppointmentStatus.Confirmed && a.Slot.StartTime.Date == day))).ToList(),
            TotalEarned = all.Where(a => a.PaymentStatus is PaymentStatus.Payable or PaymentStatus.PaidOut).Sum(a => a.DoctorEarning)
        });
    }

    public async Task<IActionResult> Appointments(string tab = "pending")
    {
        var me = await Me();
        if (me == null) return Forbid();
        var all = await MyAppointments(me.Id);

        tab = tab is "completed" or "cancelled" ? tab : "pending";
        // unpaid reservations are not shown to doctors: they are not appointments yet
        var items = tab switch
        {
            "completed" => all.Where(a => a.Status == AppointmentStatus.Completed),
            "cancelled" => all.Where(a => a.Status == AppointmentStatus.RescheduleNeeded || (a.Status == AppointmentStatus.Cancelled && a.PaymentStatus != PaymentStatus.Unpaid)),
            _ => all.Where(a => a.Status == AppointmentStatus.Confirmed)
        };
        items = tab == "pending" ? items.OrderBy(a => a.Slot.StartTime) : items.OrderByDescending(a => a.Slot.StartTime);

        return View(new PortalAppointmentsVm { Tab = tab, Items = items.ToList() });
    }

    [HttpPost]
    public async Task<IActionResult> Complete(int id)
    {
        var me = await Me();
        if (me == null) return Forbid();
        var result = await _booking.CompleteAsync(me.Id, id);
        TempData[result.Success ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Appointments));
    }

    [HttpPost]
    public async Task<IActionResult> CancelAppointment(int id, string? reason)
    {
        var me = await Me();
        if (me == null) return Forbid();
        reason = Rules.Clean(reason);
        if (reason.Length < 5 || reason.Length > 150 || reason.Contains('<') || reason.Contains('>'))
        {
            TempData["Error"] = "Write a reason for the patient (5 to 150 characters, no < or >).";
            return RedirectToAction(nameof(Appointments));
        }
        var result = await _booking.DoctorCancelAsync(me.Id, id, reason);
        TempData[result.Success ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Appointments));
    }

    public async Task<IActionResult> Slots(DateTime? date)
    {
        var me = await Me();
        if (me == null) return Forbid();
        var now = DateTime.Now;
        var today = now.Date;
        var end = today.AddDays(7);
        var selected = date.HasValue && date.Value.Date >= today && date.Value.Date < end ? date.Value.Date : today;

        var slots = await _db.Slots.Include(s => s.Location).ThenInclude(l => l.Hospital).Where(s => s.DoctorId == me.Id && s.StartTime > now && s.StartTime < end && s.Location.IsActive)
            .OrderBy(s => s.StartTime).ToListAsync();

        return View(new PortalSlotsVm
        {
            Doctor = me,
            SelectedDate = selected,
            Days = Enumerable.Range(0, 7).Select(i => today.AddDays(i))
                .Select(d => new DayOption { Date = d, FreeSlots = slots.Count(s => s.StartTime.Date == d && !s.IsBooked) }).ToList(),
            Slots = slots.Where(s => s.StartTime.Date == selected).ToList()
        });
    }

    [HttpPost]
    public async Task<IActionResult> DeleteSlot(int id, string? date)
    {
        var me = await Me();
        if (me == null) return Forbid();
        var slot = await _db.Slots.FirstOrDefaultAsync(s => s.Id == id && s.DoctorId == me.Id);
        if (slot == null || slot.IsBooked)
            TempData["Error"] = "Booked slots cannot be removed.";
        else
        {
            _db.Slots.Remove(slot);
            await _db.SaveChangesAsync();
            TempData["Success"] = "Slot removed.";
        }
        return RedirectToAction(nameof(Slots), new { date });
    }

    // ---------------- reviews & ratings ----------------
    public async Task<IActionResult> Reviews()
    {
        var me = await Me();
        if (me == null) return Forbid();
        var list = await _db.Reviews.Include(r => r.Patient).Include(r => r.Appointment).ThenInclude(a => a.Slot)
            .Where(r => r.DoctorId == me.Id).OrderByDescending(r => r.CreatedAt).ToListAsync();
        var counts = new int[6];
        foreach (var r in list) counts[r.Rating]++;
        return View(new PortalReviewsVm { Doctor = me, Reviews = list, Counts = counts });
    }

    // ---------------- earnings ----------------
    public async Task<IActionResult> Earnings()
    {
        var me = await Me();
        if (me == null) return Forbid();
        var all = await MyAppointments(me.Id);
        var done = all.Where(a => a.Status == AppointmentStatus.Completed).OrderByDescending(a => a.Slot.StartTime).ToList();

        return View(new PortalEarningsVm
        {
            Doctor = me,
            Items = done,
            Payable = done.Where(a => a.PaymentStatus == PaymentStatus.Payable).Sum(a => a.DoctorEarning),
            PaidOut = done.Where(a => a.PaymentStatus == PaymentStatus.PaidOut).Sum(a => a.DoctorEarning),
            TotalCommission = done.Sum(a => a.CommissionAmount),
            Pending = all.Where(a => a.Status == AppointmentStatus.Confirmed).Sum(a => a.DoctorEarning),
            Payouts = await _db.Payouts.Where(p => p.DoctorId == me.Id).OrderByDescending(p => p.CreatedAt).ToListAsync()
        });
    }

    // ---------------- practice locations + weekly schedule (part of the profile settings) ----------------
    private static List<BlockInput> RowsFor(IEnumerable<ScheduleBlock>? blocks)
    {
        var list = blocks?.ToList() ?? new List<ScheduleBlock>();
        var rows = new List<BlockInput>();
        foreach (var day in ScheduleService.WeekOrder)
        {
            var mine = list.Where(b => b.Day == day).OrderBy(b => b.StartTime).ToList();
            for (var i = 0; i < 2; i++)
                rows.Add(i < mine.Count ? new BlockInput { Day = day, Start = mine[i].StartTime, End = mine[i].EndTime } : new BlockInput { Day = day });
        }
        return rows;
    }

    private async Task<PortalLocationsVm> LocationsVm(Doctor me)
    {
        var locs = await _db.DoctorLocations.Include(l => l.Hospital).Include(l => l.Blocks)
            .Where(l => l.DoctorId == me.Id && l.IsActive).OrderBy(l => l.Id).ToListAsync();
        var now = DateTime.Now;
        var cards = new List<LocationCardVm>();
        foreach (var l in locs)
            cards.Add(new LocationCardVm
            {
                Location = l, Rows = RowsFor(l.Blocks),
                UpcomingBooked = await _db.Appointments.CountAsync(a => a.Slot.DoctorLocationId == l.Id && a.Slot.StartTime > now
                    && (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.RescheduleNeeded))
            });
        var activeIds = locs.Select(l => l.HospitalId).ToList();
        return new PortalLocationsVm
        {
            Doctor = me, Cards = cards, NewCard = new LocationCardVm { Rows = RowsFor(null) },
            Hospitals = await _db.Hospitals.Where(h => h.IsApproved && !activeIds.Contains(h.Id)).OrderBy(h => h.Name).ToListAsync()
        };
    }

    [HttpGet]
    public async Task<IActionResult> Locations()
    {
        var me = await Me();
        if (me == null) return Forbid();
        return View(await LocationsVm(me));
    }

    [HttpPost]
    public async Task<IActionResult> SaveLocation(int id, int slotMinutes, List<BlockInput> rows)
    {
        var me = await Me();
        if (me == null) return Forbid();
        var loc = await _db.DoctorLocations.Include(l => l.Hospital).FirstOrDefaultAsync(l => l.Id == id && l.DoctorId == me.Id && l.IsActive);
        if (loc == null) return NotFound();

        if (slotMinutes is not (15 or 20 or 30)) { TempData["Error"] = "Choose 15, 20 or 30 minutes per visit."; return RedirectToAction(nameof(Locations)); }
        var (blocks, error) = await _schedule.ValidateAsync(me.Id, loc.Id, slotMinutes, rows ?? new());
        if (error == null && blocks!.Count == 0) error = "Add at least one weekly sitting, or remove this location.";
        if (error != null) { TempData["Error"] = $"{loc.Hospital.Name}: {error}"; return RedirectToAction(nameof(Locations)); }

        loc.SlotMinutes = slotMinutes;
        await _db.SaveChangesAsync();
        await _schedule.SaveBlocksAsync(loc, blocks!);
        TempData["Success"] = $"Schedule for {loc.Hospital.Name} saved. Patients can now book these days and times.";
        return RedirectToAction(nameof(Locations));
    }

    [HttpPost]
    public async Task<IActionResult> AddLocation(int hospitalId, string? newName, string? newAddress, bool newIsClinic, int slotMinutes, List<BlockInput> rows)
    {
        var me = await Me();
        if (me == null) return Forbid();
        if (slotMinutes is not (15 or 20 or 30)) { TempData["Error"] = "Choose 15, 20 or 30 minutes per visit."; return RedirectToAction(nameof(Locations)); }

        Hospital? hospital = null;
        if (hospitalId > 0)
        {
            hospital = await _db.Hospitals.FirstOrDefaultAsync(h => h.Id == hospitalId && h.IsApproved);
            if (hospital == null) { TempData["Error"] = "Choose a hospital or clinic."; return RedirectToAction(nameof(Locations)); }
        }
        else if (hospitalId == 0)
        {
            newName = Rules.Clean(newName); newAddress = Rules.Clean(newAddress);
            if (!System.Text.RegularExpressions.Regex.IsMatch(newName, Rules.HospitalPattern)) { TempData["Error"] = Rules.HospitalMessage; return RedirectToAction(nameof(Locations)); }
            if (!System.Text.RegularExpressions.Regex.IsMatch(newAddress, Rules.AddressPattern)) { TempData["Error"] = Rules.AddressMessage; return RedirectToAction(nameof(Locations)); }
            // the same clinic may already exist (another doctor added it): reuse it instead of duplicating
            hospital = await _db.Hospitals.FirstOrDefaultAsync(h => h.City == "Lahore" && h.Name == newName);
            hospital ??= new Hospital { Name = newName, City = "Lahore", Address = newAddress, IsClinic = newIsClinic, IsApproved = true };
        }
        else { TempData["Error"] = "Choose a hospital or clinic, or add your own."; return RedirectToAction(nameof(Locations)); }

        var (blocks, error) = await _schedule.ValidateAsync(me.Id, null, slotMinutes, rows ?? new());
        if (error == null && blocks!.Count == 0) error = "Add at least one weekly sitting for this location.";
        if (error != null) { TempData["Error"] = error; return RedirectToAction(nameof(Locations)); }

        if (hospital.Id == 0) { _db.Hospitals.Add(hospital); await _db.SaveChangesAsync(); }
        var loc = await _db.DoctorLocations.FirstOrDefaultAsync(l => l.DoctorId == me.Id && l.HospitalId == hospital.Id);
        if (loc is { IsActive: true }) { TempData["Error"] = $"{hospital.Name} is already one of your locations. Edit its schedule below."; return RedirectToAction(nameof(Locations)); }
        if (loc == null) { loc = new DoctorLocation { DoctorId = me.Id, HospitalId = hospital.Id }; _db.DoctorLocations.Add(loc); }
        loc.IsActive = true;
        loc.SlotMinutes = slotMinutes;
        await _db.SaveChangesAsync();
        await _schedule.SaveBlocksAsync(loc, blocks!);
        TempData["Success"] = $"{hospital.Name} was added. Patients can now choose it when booking.";
        return RedirectToAction(nameof(Locations));
    }

    [HttpPost]
    public async Task<IActionResult> RemoveLocation(int id)
    {
        var me = await Me();
        if (me == null) return Forbid();
        var (ok, message) = await _schedule.RemoveLocationAsync(me.Id, id);
        TempData[ok ? "Success" : "Error"] = message;
        return RedirectToAction(nameof(Locations));
    }

    // ---------------- profile ----------------
    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var me = await Me();
        if (me == null) return Forbid();
        var user = await _db.Users.FindAsync(User.GetUserId());
        return View(new PortalProfilePageVm
        {
            Doctor = me,
            Locations = await _db.DoctorLocations.Include(l => l.Hospital).Include(l => l.Blocks).Where(l => l.DoctorId == me.Id && l.IsActive).OrderBy(l => l.Id).ToListAsync(),
            Form = new PortalProfileVm
            {
                Fee = me.Fee, SlotMinutes = me.SlotMinutes, About = me.About, Expertise = me.Expertise, Phone = user?.Phone ?? "",
                PayoutMethod = me.PayoutMethod, PayoutBank = Banks.FindByName(me.PayoutBank)?.Code, PayoutTitle = me.PayoutTitle, PayoutAccount = me.PayoutAccount
            }
        });
    }

    [HttpPost]
    public async Task<IActionResult> Profile([Bind(Prefix = "Form")] PortalProfileVm form)
    {
        var me = await Me();
        if (me == null) return Forbid();

        form.About = Rules.Clean(form.About);
        form.Expertise = Rules.Clean(form.Expertise);
        form.PayoutTitle = Rules.Clean(form.PayoutTitle);
        form.PayoutAccount = (form.PayoutAccount ?? "").Trim().Replace(" ", "").ToUpperInvariant();

        form.SlotMinutes = me.SlotMinutes;   // visit length is set per location now
        if (!Rules.PayMethods.Contains(form.PayoutMethod)) ModelState.AddModelError("Form.PayoutMethod", "Choose a payout method.");
        else if (Rules.CheckAccount(form.PayoutMethod, form.PayoutAccount, iban: true) is string err) ModelState.AddModelError("Form.PayoutAccount", err);
        var payoutBank = form.PayoutMethod == "Bank" ? Banks.Find(form.PayoutBank) : null;
        if (form.PayoutMethod == "Bank" && payoutBank == null) ModelState.AddModelError("Form.PayoutBank", "Select your bank.");

        if (!ModelState.IsValid) return View(new PortalProfilePageVm { Doctor = me, Form = form, Locations = await _db.DoctorLocations.Include(l => l.Hospital).Include(l => l.Blocks).Where(l => l.DoctorId == me.Id && l.IsActive).OrderBy(l => l.Id).ToListAsync() });

        me.Fee = form.Fee;               // only affects new bookings: old ones keep the fee they were booked at
        me.About = form.About;
        me.Expertise = form.Expertise;
        me.PayoutMethod = form.PayoutMethod;
        me.PayoutBank = payoutBank?.Name;
        me.PayoutTitle = form.PayoutTitle;
        me.PayoutAccount = form.PayoutAccount;
        var user = await _db.Users.FindAsync(User.GetUserId());
        if (user != null) user.Phone = form.Phone;
        await _db.SaveChangesAsync();

        TempData["Success"] = "Profile saved.";
        return RedirectToAction(nameof(Profile));
    }
}
