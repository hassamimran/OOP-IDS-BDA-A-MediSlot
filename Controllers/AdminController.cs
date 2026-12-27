using System.Text.RegularExpressions;
using MediSlot.Data;
using MediSlot.Helpers;
using MediSlot.Models;
using MediSlot.Services;
using MediSlot.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Controllers;

[Authorize(Roles = "Admin")]
public class AdminController : Controller
{
    private static readonly Regex RefRx = new(@"^[A-Za-z0-9\-]{6,30}\z", RegexOptions.Compiled);
    private const string RefMessage = "Enter the transfer reference / transaction ID (6 to 30 letters, numbers or dashes).";

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly BookingService _booking;
    private readonly LicenseStorage _licenses;
    private readonly ScheduleService _schedule;
    private readonly IMailSender _mail;
    private readonly IPaymentGateway _gateway;
    private readonly IConfiguration _cfg;

    public AdminController(AppDbContext db, IPasswordHasher<User> hasher, BookingService booking, LicenseStorage licenses, ScheduleService schedule, IMailSender mail, IPaymentGateway gateway, IConfiguration cfg)
    {
        _db = db;
        _hasher = hasher;
        _booking = booking;
        _licenses = licenses;
        _schedule = schedule;
        _mail = mail;
        _gateway = gateway;
        _cfg = cfg;
    }

    private IQueryable<Appointment> Appts() => _db.Appointments
        .Include(a => a.Patient).Include(a => a.Doctor).Include(a => a.Slot);

    public async Task<IActionResult> Dashboard()
    {
        var all = (await Appts().ToListAsync()).Where(a => a.PaymentStatus != PaymentStatus.Unpaid).ToList();
        var waLive = !string.IsNullOrWhiteSpace(_cfg["WhatsApp:AccessToken"]) && !string.IsNullOrWhiteSpace(_cfg["WhatsApp:PhoneNumberId"]);
        return View(new AdminDashboardVm
        {
            Integrations = new()
            {
                new("Email (sign-up & login OTP codes)", _mail.IsReal, "Live: codes are emailed through your SMTP server.", "Not connected: codes are shown on screen or in the server console. Fill in the Email section of appsettings.json."),
                new("WhatsApp reminders", waLive, "Live: reminders go out through the WhatsApp Business API.", "Not set up: no WhatsApp message is sent. Fill in the WhatsApp section of appsettings.json."),
                new("Payments (JazzCash, Easypaisa, cards)", _gateway.IsLive, "Live: payments go through your payment provider.", "Not connected: no real money moves and no app approval is sent. A merchant account and a gateway class are needed.")
            },
            Patients = await _db.Users.CountAsync(u => u.Role == "Patient"),
            Doctors = await _db.Doctors.CountAsync(d => d.Status == VerificationStatus.Verified),
            PendingDoctors = await _db.Doctors.CountAsync(d => d.Status == VerificationStatus.Pending),
            Appointments = all.Count,
            FundsHeld = all.Where(a => a.PaymentStatus == PaymentStatus.Held).Sum(a => a.Fee),
            PayoutsDue = all.Where(a => a.PaymentStatus == PaymentStatus.Payable).Sum(a => a.DoctorEarning),
            RefundsDue = all.Where(a => a.PaymentStatus == PaymentStatus.RefundDue).Sum(a => a.Fee),
            CommissionEarned = all.Where(a => a.PaymentStatus is PaymentStatus.Payable or PaymentStatus.PaidOut).Sum(a => a.CommissionAmount),
            Last7 = Enumerable.Range(0, 7).Select(i => DateTime.Today.AddDays(i - 6)).Select(day => (day.ToString("ddd d"), all.Count(a => a.CreatedAt.Date == day))).ToList(),
            Recent = all.OrderByDescending(a => a.CreatedAt).Take(8).ToList()
        });
    }

    // ---------------- users ----------------
    private async Task<bool> IsMainAdmin() { var uid = User.GetUserId(); return await _db.Users.AnyAsync(u => u.Id == uid && u.IsSuperAdmin); }

    private async Task<AdminUsersVm> UsersVm(string role, AddAdminVm? form = null)
    {
        var q = _db.Users.AsQueryable();
        if (role == "patient") q = q.Where(u => u.Role == "Patient");
        else if (role == "doctor") q = q.Where(u => u.Role == "Doctor");
        else if (role == "admin") q = q.Where(u => u.Role == "Admin");
        else role = "all";
        var main = await IsMainAdmin();
        return new AdminUsersVm { Role = role, CanAddAdmins = main, IsMainAdmin = main, Form = form ?? new AddAdminVm(), Users = await q.OrderBy(u => u.Role).ThenBy(u => u.FullName).ToListAsync() };
    }

    public async Task<IActionResult> Users(string role = "all") => View(await UsersVm(role));

    [HttpPost]
    public async Task<IActionResult> ToggleUser(int id, string role = "all")
    {
        var user = await _db.Users.FindAsync(id);
        if (user == null) TempData["Error"] = "User not found.";
        else if (user.Id == User.GetUserId()) TempData["Error"] = "You cannot suspend your own account.";
        else if (user.IsSuperAdmin) TempData["Error"] = "The main admin account cannot be suspended.";
        else if (user.Role == "Admin" && !await IsMainAdmin()) TempData["Error"] = "Only the main admin can suspend other admins.";
        else
        {
            user.IsActive = !user.IsActive;
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{user.FullName} is now {(user.IsActive ? "active" : "suspended")}.";
        }
        return RedirectToAction(nameof(Users), new { role });
    }

    [HttpPost]
    public async Task<IActionResult> AddAdmin([Bind(Prefix = "Form")] AddAdminVm form)
    {
        if (!await IsMainAdmin()) return Forbid();   // only the main admin can add admins
        form.FullName = Rules.Clean(form.FullName);
        form.Email = (form.Email ?? "").Trim().ToLowerInvariant();
        if (ModelState.IsValid && (await _db.Users.AnyAsync(u => u.Email == form.Email) || await _db.Doctors.AnyAsync(d => d.Email == form.Email && d.Status == VerificationStatus.Pending)))
            ModelState.AddModelError("Form.Email", "This email already has an account or a pending application.");
        if (!ModelState.IsValid) { form.Password = ""; return View("Users", await UsersVm("admin", form)); }

        var user = new User { FullName = form.FullName, Email = form.Email, Phone = form.Phone, Role = "Admin", IsSuperAdmin = false };
        user.PasswordHash = _hasher.HashPassword(user, form.Password);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Admin account created for {user.FullName}.";
        return RedirectToAction(nameof(Users), new { role = "admin" });
    }

    // ---------------- doctor verification ----------------
    public async Task<IActionResult> Doctors(string tab = "pending")
    {
        var all = _db.Doctors.Include(d => d.Hospital).Include(d => d.Specialty).Include(d => d.User);
        var status = tab == "verified" ? VerificationStatus.Verified : tab == "unverified" ? VerificationStatus.Unverified : VerificationStatus.Pending;
        tab = status.ToString().ToLower();

        var items = await all.Where(d => d.Status == status).ToListAsync();
        items = status == VerificationStatus.Pending ? items.OrderBy(d => d.SubmittedAt).ToList() : items.OrderBy(d => d.FullName).ToList();

        return View(new AdminDoctorsVm
        {
            Tab = tab,
            Items = items,
            PendingCount = await _db.Doctors.CountAsync(d => d.Status == VerificationStatus.Pending),
            VerifiedCount = await _db.Doctors.CountAsync(d => d.Status == VerificationStatus.Verified),
            UnverifiedCount = await _db.Doctors.CountAsync(d => d.Status == VerificationStatus.Unverified)
        });
    }

    public async Task<IActionResult> Review(int id)
    {
        var d = await _db.Doctors.Include(x => x.Hospital).Include(x => x.Specialty).Include(x => x.User).FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        return View(new AdminDoctorReviewVm
        {
            Doctor = d,
            Account = d.User,
            OtherDoctorsAtPlace = await _db.Doctors.CountAsync(x => x.HospitalId == d.HospitalId && x.Id != d.Id)
        });
    }

    // only the admin can open an uploaded document; it is decrypted on the way out
    public async Task<IActionResult> Document(int id, string kind)
    {
        var d = await _db.Doctors.FindAsync(id);
        var name = kind switch { "front" => d?.CnicFrontFile, "back" => d?.CnicBackFile, "pmdc" => d?.PmdcCertificateFile, _ => null };
        var content = _licenses.Read(name);
        if (content == null) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "sandbox";
        Response.Headers["Cache-Control"] = "no-store";
        return File(content, LicenseStorage.ContentType(name!));
    }

    // sends the decision to the doctor; a mail problem must not undo the decision
    private async Task Notify(string email, string subject, string body)
    {
        try { await _mail.SendAsync(email, subject, body); }
        catch (Exception) { TempData["Error"] = "The decision was saved, but the email to the doctor could not be sent."; }
    }

    [HttpPost]
    public async Task<IActionResult> Approve(int id, bool cnicMatches, bool nameMatches, bool notExpired)
    {
        var d = await _db.Doctors.Include(x => x.Hospital).FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        if (d.Status != VerificationStatus.Pending) return RedirectToAction(nameof(Review), new { id });

        string? error = null;
        if (!cnicMatches || !nameMatches || !notExpired) error = "Tick all three checks before approving.";
        else if (d.PmdcExpiry.Date < DateTime.Today) error = "The PMDC certificate has expired. Reject this application.";
        else if (new[] { d.CnicFrontFile, d.CnicBackFile, d.PmdcCertificateFile }.Any(f => _licenses.PathFor(f) == null)) error = "A required document is missing.";
        else if (await _db.Users.AnyAsync(u => u.Email == d.Email)) error = "An account with this email already exists.";
        if (error != null)
        {
            TempData["Error"] = error;
            return RedirectToAction(nameof(Review), new { id });
        }

        // approval is what creates the doctor's account
        d.User = new User { FullName = d.FullName, Email = d.Email, Phone = d.Phone, Role = "Doctor", PasswordHash = d.ApplicantPasswordHash! };
        d.ApplicantPasswordHash = null;
        d.Status = VerificationStatus.Verified;
        d.ReviewedAt = DateTime.Now;
        d.Hospital.IsApproved = true;
        await _db.SaveChangesAsync();
        await _schedule.CreateDefaultLocationAsync(d);   // first schedule: Mon-Sat 10:00-14:00 at their hospital (the doctor can change it)
        await Notify(d.Email, "Your MediSlot account is verified", $"Dear {d.FullName}, your documents were verified. You can now log in to MediSlot with your email and password.");
        TempData["Success"] = $"{d.FullName} is verified. The account is created and visible to patients.";
        return RedirectToAction(nameof(Doctors), new { tab = "pending" });
    }

    [HttpPost]
    public async Task<IActionResult> Reject(int id, string? reason)
    {
        var d = await _db.Doctors.FindAsync(id);
        if (d == null) return NotFound();
        if (d.Status != VerificationStatus.Pending) return RedirectToAction(nameof(Review), new { id });

        reason = Rules.Clean(reason);
        if (reason.Length < 5 || reason.Length > 200 || reason.Contains('<') || reason.Contains('>'))
        {
            TempData["Error"] = "Write a reason for the doctor (5 to 200 characters, no < or >).";
            return RedirectToAction(nameof(Review), new { id });
        }
        d.Status = VerificationStatus.Unverified;
        d.RejectionReason = reason;
        d.ReviewedAt = DateTime.Now;
        await _db.SaveChangesAsync();
        await Notify(d.Email, "Your MediSlot application was not approved", $"Dear {d.FullName}, your application was not approved. Reason: {reason}");
        TempData["Success"] = $"{d.FullName} is marked unverified.";
        return RedirectToAction(nameof(Doctors), new { tab = "pending" });
    }

    // ---------------- payments received from patients ----------------
    public async Task<IActionResult> Payments(string tab = "held")
    {
        var q = Appts().Where(a => a.PaymentStatus != PaymentStatus.Unpaid);
        if (tab == "refunds") q = q.Where(a => a.PaymentStatus == PaymentStatus.RefundDue);
        else if (tab == "all") { }
        else { tab = "held"; q = q.Where(a => a.PaymentStatus == PaymentStatus.Held); }

        var items = (await q.ToListAsync()).OrderByDescending(a => a.CreatedAt).ToList();
        var ids = items.Select(a => a.Id).ToList();
        return View(new AdminPaymentsVm
        {
            Tab = tab,
            Items = items,
            Payments = await _db.Payments.Where(p => p.Status == PaymentRequestStatus.Approved && ids.Contains(p.AppointmentId)).ToDictionaryAsync(p => p.AppointmentId),
            HeldCount = await _db.Appointments.CountAsync(a => a.PaymentStatus == PaymentStatus.Held),
            RefundCount = await _db.Appointments.CountAsync(a => a.PaymentStatus == PaymentStatus.RefundDue)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Refund(int id, string? reference)
    {
        reference = (reference ?? "").Trim().ToUpperInvariant();
        if (!RefRx.IsMatch(reference)) { TempData["Error"] = RefMessage; return RedirectToAction(nameof(Payments), new { tab = "refunds" }); }
        var r = await _booking.MarkRefundedAsync(id, reference);
        TempData[r.Success ? "Success" : "Error"] = r.Message;
        return RedirectToAction(nameof(Payments), new { tab = "refunds" });
    }

    // ---------------- payouts to doctors ----------------
    public async Task<IActionResult> Payouts()
    {
        var payable = await _db.Appointments.Include(a => a.Doctor)
            .Where(a => a.PaymentStatus == PaymentStatus.Payable).ToListAsync();
        return View(new AdminPayoutsVm
        {
            Due = payable.GroupBy(a => a.Doctor).Select(g => new DoctorDue { Doctor = g.Key, Amount = g.Sum(a => a.DoctorEarning), Count = g.Count() })
                         .OrderByDescending(x => x.Amount).ToList(),
            History = await _db.Payouts.Include(p => p.Doctor).OrderByDescending(p => p.CreatedAt).Take(50).ToListAsync()
        });
    }

    [HttpPost]
    public async Task<IActionResult> PayDoctor(int doctorId, string? reference)
    {
        reference = (reference ?? "").Trim().ToUpperInvariant();
        if (!RefRx.IsMatch(reference)) { TempData["Error"] = RefMessage; return RedirectToAction(nameof(Payouts)); }
        var r = await _booking.PayDoctorAsync(doctorId, reference);
        TempData[r.Success ? "Success" : "Error"] = r.Message;
        return RedirectToAction(nameof(Payouts));
    }

    // ---------------- settings ----------------
    [HttpGet]
    public async Task<IActionResult> Settings() => View(new SettingsVm { CommissionPercent = (await _db.Settings.FirstAsync()).CommissionPercent });

    [HttpPost]
    public async Task<IActionResult> Settings(SettingsVm vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var s = await _db.Settings.FirstAsync();
        s.CommissionPercent = vm.CommissionPercent;
        await _db.SaveChangesAsync();
        TempData["Success"] = $"Settings saved. Commission {vm.CommissionPercent}% applies to new bookings.";
        return RedirectToAction(nameof(Settings));
    }
}
