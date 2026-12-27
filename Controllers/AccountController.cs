using System.Security.Claims;
using MediSlot.Data;
using MediSlot.Helpers;
using MediSlot.Services;
using MediSlot.Models;
using MediSlot.ViewModels;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.Http;

namespace MediSlot.Controllers;

public class AccountController : Controller
{
    private readonly AppDbContext _db;
    private readonly IPasswordHasher<User> _hasher;
    private readonly IMemoryCache _cache;
    private readonly LicenseStorage _licenses;
    private readonly SignupOtpService _otp;
    private readonly LoginOtpService _loginOtp;
    private readonly IConfiguration _cfg;

    // brute-force protection: 5 wrong passwords locks that email for 15 minutes
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutTime = TimeSpan.FromMinutes(15);
    private record LoginAttempts(int Count, DateTime? LockedUntil);

    // used so a wrong email takes the same time as a wrong password (prevents email guessing by timing)
    private static readonly User DummyUser = new();
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(DummyUser, "Dummy#Pass1");

    public AccountController(AppDbContext db, IPasswordHasher<User> hasher, IMemoryCache cache, LicenseStorage licenses, SignupOtpService otp, LoginOtpService loginOtp, IConfiguration cfg)
    {
        _db = db;
        _hasher = hasher;
        _cache = cache;
        _licenses = licenses;
        _otp = otp;
        _loginOtp = loginOtp;
        _cfg = cfg;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null) => View(new LoginVm { ReturnUrl = returnUrl });

    [HttpPost]
    public async Task<IActionResult> Login(LoginVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        var email = vm.Email.Trim().ToLowerInvariant();
        var key = "login:" + email;
        var attempts = _cache.Get<LoginAttempts>(key) ?? new LoginAttempts(0, null);

        if (attempts.LockedUntil is DateTime until && until > DateTime.UtcNow)
        {
            var mins = (int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes);
            ModelState.AddModelError("", $"Too many failed attempts. Please try again in {mins} minute(s).");
            return View(vm);
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email);
        // a doctor who is not verified has no account yet, only an application
        var application = user != null ? null : await _db.Doctors.Where(d => d.Email == email && d.UserId == null && d.Status != VerificationStatus.Verified)
            .OrderByDescending(d => d.SubmittedAt).FirstOrDefaultAsync();
        var result = user == null
            ? _hasher.VerifyHashedPassword(DummyUser, application?.ApplicantPasswordHash ?? DummyHash, vm.Password)   // same cost as a real check
            : _hasher.VerifyHashedPassword(user, user.PasswordHash, vm.Password);

        if (application != null && result != PasswordVerificationResult.Failed)
        {
            _cache.Remove(key);
            ModelState.AddModelError("", application.Status == VerificationStatus.Pending
                ? "Your application is pending verification. You can log in once the admin approves it."
                : $"Your application is unverified: {application.RejectionReason} You can sign up again with corrected documents.");
            vm.Password = "";
            return View(vm);
        }

        if (user == null || result == PasswordVerificationResult.Failed)
        {
            var count = attempts.Count + 1;
            var locked = count >= MaxFailedAttempts;
            _cache.Set(key, new LoginAttempts(locked ? 0 : count, locked ? DateTime.UtcNow.Add(LockoutTime) : null), LockoutTime);
            ModelState.AddModelError("", locked
                ? $"Too many failed attempts. Please try again in {(int)LockoutTime.TotalMinutes} minutes."
                : "Invalid email or password.");
            vm.Password = "";
            return View(vm);
        }

        if (!user.IsActive)
        {
            ModelState.AddModelError("", "This account has been suspended. Please contact MediSlot support.");
            vm.Password = "";
            return View(vm);
        }

        _cache.Remove(key);
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = _hasher.HashPassword(user, vm.Password);
            await _db.SaveChangesAsync();
        }

        // Admins and doctors sign in with email and password only, without an OTP
        if (user.Role == "Admin" || user.Role == "Doctor")
        {
            await SignInUser(user);
            if (!string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl)) return LocalRedirect(vm.ReturnUrl);
            return RedirectToAction("Dashboard", user.Role == "Admin" ? "Admin" : "DoctorPortal");
        }

        // 2FA: require a 6-digit email OTP before completing sign-in
        var (token, code) = await _loginOtp.StartAsync(user, vm.ReturnUrl);
        if (token == null)
        {
            ModelState.AddModelError("", "We could not send the verification code to your email. Please try again.");
            vm.Password = "";
            return View(vm);
        }
        if (ShowDemoCode) TempData[DemoLoginOtpKey(token)] = code;
        return RedirectToAction(nameof(VerifyLogin), new { token });
    }

    private static string DemoLoginOtpKey(string token) => "DemoLoginOtp:" + token;

    [HttpGet]
    public IActionResult VerifyLogin(string token)
    {
        var p = _loginOtp.Find(token ?? "");
        if (p == null) { TempData["Error"] = "This verification has expired. Please log in again."; return RedirectToAction(nameof(Login)); }
        return View(new VerifyLoginOtpVm
        {
            Token = p.Token,
            MaskedEmail = LoginOtpService.MaskEmail(p.Email),
            SecondsToResend = _loginOtp.SecondsUntilResend(p),
            DemoCode = ShowDemoCode ? TempData.Peek(DemoLoginOtpKey(p.Token)) as string : null
        });
    }

    [HttpPost]
    public async Task<IActionResult> VerifyLogin(string token, string? code)
    {
        token ??= "";
        code = (code ?? "").Trim();
        var p = _loginOtp.Find(token);
        if (p == null) { TempData["Error"] = "This verification has expired. Please log in again."; return RedirectToAction(nameof(Login)); }

        IActionResult Again(string error)
        {
            ModelState.AddModelError("code", error);
            return View(new VerifyLoginOtpVm
            {
                Token = token,
                MaskedEmail = LoginOtpService.MaskEmail(p.Email),
                SecondsToResend = _loginOtp.SecondsUntilResend(p),
                DemoCode = ShowDemoCode ? TempData.Peek(DemoLoginOtpKey(token)) as string : null
            });
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[0-9]{6}$")) return Again("Enter the 6-digit code from the email.");

        var (result, pending) = _loginOtp.Verify(token, code);
        switch (result)
        {
            case OtpResult.Wrong:
                return Again($"That code is not correct. {LoginOtpService.MaxAttempts - pending!.Attempts} tries left.");
            case OtpResult.TooManyAttempts:
                TempData.Remove(DemoLoginOtpKey(token));
                TempData["Error"] = "Too many wrong codes. Please log in again.";
                return RedirectToAction(nameof(Login));
            case OtpResult.Expired:
            case OtpResult.NotFound:
                TempData.Remove(DemoLoginOtpKey(token));
                TempData["Error"] = "This code has expired. Please log in again.";
                return RedirectToAction(nameof(Login));
        }

        _loginOtp.Remove(token);
        TempData.Remove(DemoLoginOtpKey(token));

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == pending!.UserId);
        if (user == null || !user.IsActive)
        {
            TempData["Error"] = "This account is no longer active. Please contact MediSlot support.";
            return RedirectToAction(nameof(Login));
        }

        await SignInUser(user);
        if (!string.IsNullOrEmpty(pending!.ReturnUrl) && Url.IsLocalUrl(pending.ReturnUrl)) return LocalRedirect(pending.ReturnUrl);
        if (user.Role == "Doctor") return RedirectToAction("Dashboard", "DoctorPortal");
        if (user.Role == "Admin") return RedirectToAction("Dashboard", "Admin");
        return RedirectToAction("Index", "Appointments");
    }

    [HttpPost]
    public async Task<IActionResult> ResendLoginOtp(string token)
    {
        token ??= "";
        var (ok, message, code) = await _loginOtp.ResendAsync(token);
        TempData[ok ? "Success" : "Error"] = message;
        if (ok && ShowDemoCode) TempData[DemoLoginOtpKey(token)] = code;
        return _loginOtp.Find(token) == null ? RedirectToAction(nameof(Login)) : RedirectToAction(nameof(VerifyLogin), new { token });
    }

    // ---------------- registration: patient or doctor ----------------
    private async Task<RegisterPageVm> PageAsync(string type, RegisterVm? patient = null, DoctorRegisterVm? doctor = null) => new()
    {
        Type = type == "Doctor" ? "Doctor" : "Patient",
        Patient = patient ?? new RegisterVm(),
        Doctor = doctor ?? new DoctorRegisterVm(),
        Specialties = await _db.Specialties.OrderBy(x => x.Name).ToListAsync(),
        Hospitals = await _db.Hospitals.Where(h => h.IsApproved).OrderBy(h => h.City).ThenBy(h => h.Name).ToListAsync()
    };

    [HttpGet]
    public async Task<IActionResult> Register(string? type = null) => View(await PageAsync(type ?? "Patient"));

    [HttpPost]
    public async Task<IActionResult> RegisterPatient(RegisterVm vm)
    {
        vm.FullName = Rules.Clean(vm.FullName);
        vm.Email = (vm.Email ?? "").Trim().ToLowerInvariant();
        if (ModelState.IsValid && await EmailTaken(vm.Email))
            ModelState.AddModelError(nameof(vm.Email), "An account with this email already exists.");
        if (!ModelState.IsValid) { vm.Password = ""; vm.ConfirmPassword = ""; return View("Register", await PageAsync("Patient", vm)); }

        // Do NOT create the account yet: e-mail a 6-digit code first
        var hash = _hasher.HashPassword(new User(), vm.Password);
        var (token, code) = await _otp.StartAsync(vm.FullName, vm.Email, vm.Phone, hash);
        if (token == null)
        {
            ModelState.AddModelError("", "We could not send the verification email. Check the address and try again.");
            vm.Password = ""; vm.ConfirmPassword = "";
            return View("Register", await PageAsync("Patient", vm));
        }
        if (ShowDemoCode) TempData["DemoOtp"] = code;
        return RedirectToAction(nameof(VerifyEmail), new { token });
    }

    private bool ShowDemoCode => !_otp.EmailIsReal && _cfg.GetValue("Email:ShowCodeOnScreen", true);

    [HttpGet]
    public async Task<IActionResult> VerifyEmail(string token)
    {
        var p = await _otp.FindAsync(token ?? "");
        if (p == null) { TempData["Error"] = "This code has expired. Please sign up again."; return RedirectToAction(nameof(Login)); }
        return View(new VerifyEmailVm
        {
            Token = p.Token, MaskedEmail = SignupOtpService.MaskEmail(p.Email), SecondsToResend = _otp.SecondsUntilResend(p),
            DemoCode = ShowDemoCode ? TempData.Peek("DemoOtp") as string : null
        });
    }

    [HttpPost]
    public async Task<IActionResult> VerifyEmail(string token, string? code)
    {
        token ??= "";
        code = (code ?? "").Trim();
        var p = await _otp.FindAsync(token);
        if (p == null) { TempData["Error"] = "This verification has expired. Please sign up again."; return RedirectToAction(nameof(Register)); }

        IActionResult Again(string error)
        {
            ModelState.AddModelError("code", error);
            return View(new VerifyEmailVm
            {
                Token = token, MaskedEmail = SignupOtpService.MaskEmail(p.Email), SecondsToResend = _otp.SecondsUntilResend(p),
                DemoCode = ShowDemoCode ? TempData.Peek("DemoOtp") as string : null
            });
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[0-9]{6}$")) return Again("Enter the 6-digit code from the email.");

        var (result, pending) = await _otp.VerifyAsync(token, code);
        switch (result)
        {
            case OtpResult.Wrong:
                return Again($"That code is not correct. {SignupOtpService.MaxAttempts - pending!.Attempts} tries left.");
            case OtpResult.TooManyAttempts:
                TempData["Error"] = "Too many wrong codes. Please sign up again.";
                return RedirectToAction(nameof(Register));
            case OtpResult.Expired:
            case OtpResult.NotFound:
                TempData["Error"] = "This code has expired. Please sign up again.";
                return RedirectToAction(nameof(Register));
        }

        // code is right
        // new patient: now the account is created
        if (await EmailTaken(pending!.Email))
        {
            await _otp.RemoveAsync(pending!);
            TempData["Error"] = "This email already has an account or a pending application. Please log in.";
            return RedirectToAction(nameof(Login));
        }
        var user = new User { FullName = pending!.FullName, Email = pending.Email, Phone = pending.Phone, Role = "Patient", PasswordHash = pending.PasswordHash };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        await _otp.RemoveAsync(pending);
        TempData.Remove("DemoOtp");

        await SignInUser(user);
        TempData["Success"] = "Email verified. Welcome to MediSlot! Find a doctor and book your first appointment.";
        return RedirectToAction("Index", "Doctors");
    }

    [HttpPost]
    public async Task<IActionResult> ResendOtp(string token)
    {
        var (ok, message, code) = await _otp.ResendAsync(token ?? "");
        TempData[ok ? "Success" : "Error"] = message;
        if (ok && ShowDemoCode) TempData["DemoOtp"] = code;
        return await _otp.FindAsync(token ?? "") == null ? RedirectToAction(nameof(Register)) : RedirectToAction(nameof(VerifyEmail), new { token });
    }

    [HttpPost]
    public async Task<IActionResult> RegisterDoctor([Bind(Prefix = "Doctor")] DoctorRegisterVm vm, IFormFile? cnicFront, IFormFile? cnicBack, IFormFile? pmdcCertificate)
    {
        // normalise first, so the checks below see clean values
        vm.FullName = Rules.Clean(vm.FullName);
        if (vm.FullName.StartsWith("Dr.", StringComparison.OrdinalIgnoreCase)) vm.FullName = Rules.Clean(vm.FullName[3..]);
        vm.Email = (vm.Email ?? "").Trim().ToLowerInvariant();
        vm.PmdcNumber = Rules.NormalizePmdc(vm.PmdcNumber);
        vm.Cnic = (vm.Cnic ?? "").Trim();
        vm.Title = Rules.Clean(vm.Title);
        vm.Qualifications = Rules.Clean(vm.Qualifications);
        vm.Expertise = Rules.Clean(vm.Expertise);
        vm.About = Rules.Clean(vm.About);
        vm.PayoutTitle = Rules.Clean(vm.PayoutTitle);
        vm.PayoutAccount = (vm.PayoutAccount ?? "").Trim().Replace(" ", "").ToUpperInvariant();

        void Bad(string field, string msg) => ModelState.AddModelError("Doctor." + field, msg);

        if (!vm.Declaration) Bad(nameof(vm.Declaration), "Please confirm that the information is true.");
        if (!Rules.Genders.Contains(vm.Gender)) Bad(nameof(vm.Gender), "Please choose your gender.");
        if (Rules.IsValidCnic(vm.Cnic) && Rules.Genders.Contains(vm.Gender) && !Rules.CnicMatchesGender(vm.Cnic, vm.Gender))
            Bad(nameof(vm.Cnic), "This CNIC does not match the gender you selected (last digit: odd = male, even = female).");
        if (!Rules.HasBaseDegree(vm.Qualifications))
            Bad(nameof(vm.Qualifications), "Qualifications must include your basic degree: MBBS (doctors) or BDS (dentists).");
        if (vm.SlotMinutes is not (15 or 20 or 30)) Bad(nameof(vm.SlotMinutes), "Choose 15, 20 or 30 minutes.");
        if (!await _db.Specialties.AnyAsync(x => x.Id == vm.SpecialtyId)) Bad(nameof(vm.SpecialtyId), "Choose your specialty.");

        // payout account must match the payout method
        if (!Rules.PayMethods.Contains(vm.PayoutMethod)) Bad(nameof(vm.PayoutMethod), "Choose a payout method.");
        else if (Rules.CheckAccount(vm.PayoutMethod, vm.PayoutAccount, iban: true) is string accErr) Bad(nameof(vm.PayoutAccount), accErr);
        var payoutBank = vm.PayoutMethod == "Bank" ? Banks.Find(vm.PayoutBank) : null;
        if (vm.PayoutMethod == "Bank" && payoutBank == null) Bad(nameof(vm.PayoutBank), "Select your bank.");

        // hospital / clinic: pick one from the list or add your own
        Hospital? hospital = null;
        if (vm.HospitalId > 0)
        {
            hospital = await _db.Hospitals.FirstOrDefaultAsync(h => h.Id == vm.HospitalId && h.IsApproved);
            if (hospital == null) Bad(nameof(vm.HospitalId), "Choose your hospital or clinic.");
        }
        else if (vm.HospitalId < 0) Bad(nameof(vm.HospitalId), "Choose your hospital or clinic, or add a new one.");
        else
        {
            vm.NewHospitalName = Rules.Clean(vm.NewHospitalName);
            vm.NewHospitalAddress = Rules.Clean(vm.NewHospitalAddress);
            if (!System.Text.RegularExpressions.Regex.IsMatch(vm.NewHospitalName, Rules.HospitalPattern)) Bad(nameof(vm.NewHospitalName), Rules.HospitalMessage);
            if (!System.Text.RegularExpressions.Regex.IsMatch(vm.NewHospitalAddress, Rules.AddressPattern)) Bad(nameof(vm.NewHospitalAddress), Rules.AddressMessage);
        }

        if (vm.PmdcExpiry is DateTime expiry && expiry.Date < DateTime.Today)
            Bad(nameof(vm.PmdcExpiry), "Your PMDC certificate has expired. Renew it before applying.");

        // uniqueness: verified accounts and pending applications
        if (await EmailTaken(vm.Email)) Bad(nameof(vm.Email), "This email already has an account or a pending application.");
        if (await _db.Doctors.AnyAsync(d => d.Status != VerificationStatus.Unverified && d.PmdcNumber == vm.PmdcNumber))
            Bad(nameof(vm.PmdcNumber), "This PMDC number is already registered or waiting for verification.");
        var cnicHash = DataCrypto.Hash(vm.Cnic);
        if (await _db.Doctors.AnyAsync(d => d.Status != VerificationStatus.Unverified && d.CnicHash == cnicHash))
            Bad(nameof(vm.Cnic), "This CNIC is already registered or waiting for verification.");

        // uploaded documents
        foreach (var (field, file, what) in new[] { ("cnicFront", cnicFront, "CNIC front"), ("cnicBack", cnicBack, "CNIC back"), ("pmdcCertificate", pmdcCertificate, "PMDC certificate") })
            if (await UploadRules.CheckAsync(file, what) is string fileError) ModelState.AddModelError(field, fileError);

        if (!ModelState.IsValid)
        {
            vm.Password = ""; vm.ConfirmPassword = "";
            return View("Register", await PageAsync("Doctor", doctor: vm));
        }

        if (hospital == null)
        {
            hospital = new Hospital
            {
                Name = vm.NewHospitalName!, City = "Lahore", Address = vm.NewHospitalAddress!,   // MediSlot works in Lahore only
               
                IsClinic = vm.NewIsClinic, IsApproved = false   // becomes visible once the admin approves this doctor
            };
            _db.Hospitals.Add(hospital);
        }

        // only an application is saved; the login account is created when the admin approves it
        _db.Doctors.Add(new Doctor
        {
            FullName = "Dr. " + vm.FullName, Title = vm.Title, Qualifications = vm.Qualifications, ExperienceYears = vm.ExperienceYears,
            Fee = vm.Fee, Rating = 0, ReviewCount = 0, SlotMinutes = vm.SlotMinutes, Expertise = vm.Expertise, About = vm.About,
            Hospital = hospital, SpecialtyId = vm.SpecialtyId,
            Email = vm.Email, Phone = vm.Phone, ApplicantPasswordHash = _hasher.HashPassword(new User(), vm.Password),
            Gender = vm.Gender, Cnic = vm.Cnic, PmdcNumber = vm.PmdcNumber, PmdcExpiry = vm.PmdcExpiry!.Value.Date,
            CnicFrontFile = await _licenses.SaveAsync(cnicFront!),
            CnicBackFile = await _licenses.SaveAsync(cnicBack!),
            PmdcCertificateFile = await _licenses.SaveAsync(pmdcCertificate!),
            Status = VerificationStatus.Pending, SubmittedAt = DateTime.Now,
            PayoutMethod = vm.PayoutMethod, PayoutBank = payoutBank?.Name, PayoutTitle = vm.PayoutTitle, PayoutAccount = vm.PayoutAccount
        });
        await _db.SaveChangesAsync();

        TempData["Success"] = "Application submitted. Its status is pending; your account will be created once the admin verifies your documents.";
        return RedirectToAction(nameof(Login));
    }

    private async Task<bool> EmailTaken(string email) =>
        await _db.Users.AnyAsync(u => u.Email == email)
        || await _db.Doctors.AnyAsync(d => d.Email == email && d.Status == VerificationStatus.Pending);

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction("Index", "Home");
    }

    private async Task SignInUser(User u)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, u.Id.ToString()),
            new(ClaimTypes.Name, u.FullName),
            new(ClaimTypes.Email, u.Email),
            new(ClaimTypes.Role, u.Role)
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    }
}
