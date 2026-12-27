using MediSlot.Data;
using MediSlot.Helpers;
using MediSlot.Models;
using MediSlot.Services;
using MediSlot.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Controllers;

[Authorize(Roles = "Patient")]
public class AppointmentsController : Controller
{
    private readonly AppDbContext _db;
    private readonly BookingService _booking;
    private readonly IConfiguration _config;

    public AppointmentsController(AppDbContext db, BookingService booking, IConfiguration config)
    {
        _db = db;
        _booking = booking;
        _config = config;
    }

    // Patient dashboard
    public async Task<IActionResult> Index()
    {
        await _booking.ReleaseExpiredAsync();
        var uid = User.GetUserId();
        var patient = await _db.Users.FindAsync(uid);
        if (patient == null) return RedirectToAction("Login", "Account");

        var all = await _db.Appointments.Where(a => a.PatientId == uid)
            .Include(a => a.Slot).ThenInclude(s => s.Location).ThenInclude(l => l.Hospital)
            .Include(a => a.Doctor).ThenInclude(d => d.Specialty)
            .Include(a => a.Doctor).ThenInclude(d => d.Hospital)
            .ToListAsync();

        var now = DateTime.Now;
        var unpaid = all.Where(a => a.Status == AppointmentStatus.PendingPayment).OrderBy(a => a.ReservedUntil).ToList();
        var upcoming = all.Where(a => a.Status == AppointmentStatus.Confirmed && a.Slot.StartTime >= now)
                          .OrderBy(a => a.Slot.StartTime).ToList();
        var reschedule = all.Where(a => a.Status == AppointmentStatus.RescheduleNeeded).OrderBy(a => a.Slot.StartTime).ToList();

        return View(new DashboardVm
        {
            Patient = patient,
            Unpaid = unpaid,
            Reschedule = reschedule,
            Upcoming = upcoming,
            Past = all.Except(upcoming).Except(unpaid).Except(reschedule).OrderByDescending(a => a.Slot.StartTime).ToList(),
            CompletedCount = all.Count(a => a.Status == AppointmentStatus.Completed),
            Reviews = await _db.Reviews.Where(r => r.PatientId == uid).ToDictionaryAsync(r => r.AppointmentId)
        });
    }

    // Step 1: patient picked a slot -> reserve it for 15 minutes and go to the payment page
    [HttpPost]
    public async Task<IActionResult> Book(int doctorId, int slotId, string phone, string? notes)
    {
        phone = (phone ?? "").Trim();
        if (!Rules.IsValidPhone(phone))
        {
            TempData["Error"] = Rules.PhoneMessage;
            return RedirectToAction("Details", "Doctors", new { id = doctorId, slotId });
        }

        notes = Rules.Clean(notes);
        if (notes.Length > Rules.NotesMax)
        {
            TempData["Error"] = $"Notes can be at most {Rules.NotesMax} characters.";
            return RedirectToAction("Details", "Doctors", new { id = doctorId, slotId });
        }
        if (notes.Contains('<') || notes.Contains('>'))
        {
            TempData["Error"] = "Notes cannot contain < or >.";
            return RedirectToAction("Details", "Doctors", new { id = doctorId, slotId });
        }

        var result = await _booking.StartAsync(User.GetUserId(), doctorId, slotId, phone, notes.Length == 0 ? null : notes);
        if (!result.Success)
        {
            TempData["Error"] = result.Message;
            return RedirectToAction("Details", "Doctors", new { id = doctorId });
        }
        return RedirectToAction(nameof(Payment), new { id = result.Appointment!.Id });
    }

    // Step 2: patient enters the JazzCash / Easypaisa / bank account to pay from
    [HttpGet]
    public async Task<IActionResult> Payment(int id)
    {
        var appt = await _booking.GetOwnAsync(User.GetUserId(), id);
        if (appt == null) return NotFound();
        if (appt.Status == AppointmentStatus.Confirmed) return RedirectToAction(nameof(Confirmed), new { id });
        if (appt.Status != AppointmentStatus.PendingPayment)
        {
            TempData["Error"] = "This reservation has expired. Please choose a slot again.";
            return RedirectToAction("Details", "Doctors", new { id = appt.DoctorId });
        }
        return View(Page(appt, new PaymentPageVm()));
    }

    // Step 3: JazzCash / Easypaisa -> send an approval request to the app. Card -> charge it right away.
    [HttpPost]
    public async Task<IActionResult> Payment(int id, string? method, string? accountNumber, string? cnicLast6,
                                             string? cardNumber, string? expiry, string? cvv)
    {
        var appt = await _booking.GetOwnAsync(User.GetUserId(), id);
        if (appt == null) return NotFound();
        if (appt.Status == AppointmentStatus.Confirmed) return RedirectToAction(nameof(Confirmed), new { id });
        if (appt.Status != AppointmentStatus.PendingPayment)
        {
            TempData["Error"] = "This reservation has expired. Please choose a slot again.";
            return RedirectToAction("Details", "Doctors", new { id = appt.DoctorId });
        }

        method = (method ?? "").Trim();
        accountNumber = (accountNumber ?? "").Trim().Replace(" ", "");
        cnicLast6 = (cnicLast6 ?? "").Trim();
        // card details are NEVER sent back to the page, even when something is wrong
        var form = new PaymentPageVm { Method = method, AccountNumber = accountNumber, CnicLast6 = cnicLast6 };

        if (!Rules.PatientPayMethods.Contains(method))
        {
            ModelState.AddModelError("method", "Choose JazzCash, Easypaisa or Bank card.");
            return View(Page(appt, form));
        }

        if (method == "Card")
        {
            var number = (cardNumber ?? "").Replace(" ", "").Replace("-", "");
            cvv = (cvv ?? "").Trim();
            if (!Rules.IsValidCardNumber(number)) ModelState.AddModelError("cardNumber", "Enter a valid card number.");
            if (!Rules.TryParseExpiry((expiry ?? "").Trim(), out var month, out var year)) ModelState.AddModelError("expiry", "Enter a valid expiry date (MM/YY) that has not passed.");
            if (!Rules.IsValidCvv(cvv)) ModelState.AddModelError("cvv", "Enter the 3 or 4 digit security code.");
            if (!ModelState.IsValid) return View(Page(appt, form));

            var paid = await _booking.PayByCardAsync(User.GetUserId(), id, number, month, year, cvv);
            if (!paid.Success)
            {
                ModelState.AddModelError("", paid.Message);
                return View(Page(appt, form));
            }
            TempData["Success"] = paid.Message;
            return RedirectToAction(nameof(Confirmed), new { id });
        }

        // JazzCash / Easypaisa
        if (Rules.CheckAccount(method, accountNumber, iban: false) is string accErr) ModelState.AddModelError("accountNumber", accErr);
        if (!Rules.IsValidCnicLast6(cnicLast6)) ModelState.AddModelError("cnicLast6", Rules.CnicLast6Message);
        if (!ModelState.IsValid) return View(Page(appt, form));

        var (result, payment) = await _booking.RequestPaymentAsync(User.GetUserId(), id, method, accountNumber, cnicLast6);
        if (!result.Success)
        {
            ModelState.AddModelError("", result.Message);
            return View(Page(appt, form));
        }
        return RedirectToAction(nameof(Waiting), new { id = payment!.Id });
    }

    private static PaymentPageVm Page(Appointment appt, PaymentPageVm form)
    {
        form.Appointment = appt;
        form.SecondsLeft = Math.Max(0, (int)((appt.ReservedUntil ?? DateTime.Now) - DateTime.Now).TotalSeconds);
        if (string.IsNullOrEmpty(form.Method) || !Rules.PatientPayMethods.Contains(form.Method)) form.Method = "JazzCash";
        return form;
    }

    // Step 4: waiting for the patient to approve the request inside their app
    [HttpGet]
    public async Task<IActionResult> Waiting(int id)
    {
        var pay = await _booking.GetOwnPaymentAsync(User.GetUserId(), id);
        if (pay == null) return NotFound();
        if (pay.Status == PaymentRequestStatus.Approved) return RedirectToAction(nameof(Confirmed), new { id = pay.AppointmentId });

        return View(new PaymentWaitVm
        {
            Payment = pay,
            Appointment = pay.Appointment,
            SecondsLeft = Math.Max(0, (int)(pay.ExpiresAt - DateTime.Now).TotalSeconds),
            Simulate = _config.GetValue("Payments:Simulate", true),
            AppName = pay.Method == "JazzCash" ? "JazzCash app" : "Easypaisa app"
        });
    }

    // the waiting page asks this every few seconds
    [HttpGet]
    public async Task<IActionResult> PaymentState(int id)
    {
        var pay = await _booking.GetOwnPaymentAsync(User.GetUserId(), id);
        if (pay == null) return NotFound();
        var status = pay.Status == PaymentRequestStatus.Pending && pay.ExpiresAt < DateTime.Now ? "Expired" : pay.Status.ToString();
        return Json(new { status, appointmentId = pay.AppointmentId });
    }

    // DEMO ONLY: stands in for tapping Approve / Decline in the JazzCash / Easypaisa / bank app
    [HttpPost]
    public async Task<IActionResult> DemoRespond(int id, bool approve)
    {
        if (!_config.GetValue("Payments:Simulate", true)) return NotFound();
        var pay = await _booking.GetOwnPaymentAsync(User.GetUserId(), id);
        if (pay == null) return NotFound();
        await _booking.ResolvePaymentAsync(id, approve);
        return RedirectToAction(nameof(Waiting), new { id });
    }

    public async Task<IActionResult> Confirmed(int id)
    {
        var appt = await _booking.GetOwnAsync(User.GetUserId(), id);
        if (appt == null) return NotFound();
        if (appt.Status == AppointmentStatus.PendingPayment) return RedirectToAction(nameof(Payment), new { id });
        ViewBag.Payment = await _db.Payments.FirstOrDefaultAsync(p => p.AppointmentId == id && p.Status == PaymentRequestStatus.Approved);
        return View(appt);
    }

    // The doctor cancelled a paid appointment: pick a new time on the same day, no new payment
    [HttpGet]
    public async Task<IActionResult> Reschedule(int id)
    {
        var (appt, slots) = await _booking.GetRescheduleAsync(User.GetUserId(), id);
        if (appt == null) { TempData["Error"] = "This appointment does not need rescheduling."; return RedirectToAction(nameof(Index)); }
        return View(new RescheduleVm { Appointment = appt, Slots = slots });
    }

    [HttpPost]
    public async Task<IActionResult> Reschedule(int id, int slotId)
    {
        var result = await _booking.RescheduleAsync(User.GetUserId(), id, slotId);
        if (!result.Success)
        {
            TempData["Error"] = result.Message;
            return RedirectToAction(nameof(Reschedule), new { id });
        }
        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(Confirmed), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> RefundInstead(int id)
    {
        var result = await _booking.RefundInsteadAsync(User.GetUserId(), id);
        TempData[result.Success ? "Success" : "Error"] = result.Message;
        return result.Success ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Reschedule), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> Cancel(int id)
    {
        var result = await _booking.CancelAsync(User.GetUserId(), id);
        TempData[result.Success ? "Success" : "Error"] = result.Message;
        return RedirectToAction(nameof(Index));
    }
}
