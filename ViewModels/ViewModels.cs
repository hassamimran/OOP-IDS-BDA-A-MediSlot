using System.ComponentModel.DataAnnotations;
using MediSlot.Helpers;
using MediSlot.Models;

namespace MediSlot.ViewModels;

public class LoginVm
{
    [Required(ErrorMessage = "Email is required."), StringLength(254)]
    [RegularExpression(Rules.EmailPattern, ErrorMessage = Rules.EmailMessage)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Password is required."), DataType(DataType.Password)]
    public string Password { get; set; } = "";

    public string? ReturnUrl { get; set; }
}

// ---------------- registration ----------------
public class RegisterVm
{
    [Required(ErrorMessage = "Full name is required.")]
    [RegularExpression(Rules.NamePattern, ErrorMessage = Rules.NameMessage)]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Email is required."), StringLength(254)]
    [RegularExpression(Rules.EmailPattern, ErrorMessage = Rules.EmailMessage)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Mobile number is required.")]
    [RegularExpression(Rules.PhonePattern, ErrorMessage = Rules.PhoneMessage)]
    [Display(Name = "Mobile number")]
    public string Phone { get; set; } = "";

    [Required(ErrorMessage = "Password is required.")]
    [StrongPassword]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Please confirm your password.")]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    [DataType(DataType.Password)] [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = "";
}

// everything a doctor must provide so the admin can verify them
public class DoctorRegisterVm
{
    // --- account ---
    [Required(ErrorMessage = "Full name is required."), RegularExpression(Rules.NamePattern, ErrorMessage = Rules.NameMessage)]
    public string FullName { get; set; } = "";

    [Required(ErrorMessage = "Please choose your gender.")]
    public string Gender { get; set; } = "";

    [Required(ErrorMessage = "Email is required."), StringLength(254), RegularExpression(Rules.EmailPattern, ErrorMessage = Rules.EmailMessage)]
    public string Email { get; set; } = "";

    [Required(ErrorMessage = "Mobile number is required."), RegularExpression(Rules.PhonePattern, ErrorMessage = Rules.PhoneMessage)]
    public string Phone { get; set; } = "";

    [Required(ErrorMessage = "Password is required."), StrongPassword]
    public string Password { get; set; } = "";

    [Required(ErrorMessage = "Please confirm your password."), Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    public string ConfirmPassword { get; set; } = "";

    // --- identity / licence ---
    [Required(ErrorMessage = "CNIC is required."), RegularExpression(Rules.CnicPattern, ErrorMessage = Rules.CnicMessage)]
    public string Cnic { get; set; } = "";

    [Required(ErrorMessage = "PMDC registration number is required."), RegularExpression(Rules.PmdcPattern, ErrorMessage = Rules.PmdcMessage)]
    public string PmdcNumber { get; set; } = "";

    [Required(ErrorMessage = "Enter the expiry date on your PMDC certificate.")]
    public DateTime? PmdcExpiry { get; set; }

    // --- professional details ---
    [Range(1, int.MaxValue, ErrorMessage = "Choose your specialty.")]
    public int SpecialtyId { get; set; }

    [Required(ErrorMessage = "Professional title is required."), StringLength(60), RegularExpression(Rules.TextPattern, ErrorMessage = Rules.TextMessage)]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "Qualifications are required."), StringLength(80), RegularExpression(Rules.TextPattern, ErrorMessage = Rules.TextMessage)]
    public string Qualifications { get; set; } = "";

    [Range(0, 60, ErrorMessage = "Experience must be 0 to 60 years.")]
    public int ExperienceYears { get; set; }

    [Required(ErrorMessage = "Add at least one area of expertise."), StringLength(200), RegularExpression(Rules.TextPattern, ErrorMessage = Rules.TextMessage)]
    public string Expertise { get; set; } = "";

    [Required(ErrorMessage = "Write a short introduction."), RegularExpression(Rules.AboutPattern, ErrorMessage = Rules.AboutMessage)]
    public string About { get; set; } = "";

    [Range(10, 20000, ErrorMessage = "Fee must be between PKR 10 and 20,000.")]
    public int Fee { get; set; } = 10;

    public int SlotMinutes { get; set; } = 20;

    // --- where you work (HospitalId 0 = "my hospital / clinic is not listed") ---
    public int HospitalId { get; set; } = -1;
    [StringLength(80)] public string? NewHospitalName { get; set; }
    [StringLength(120)] public string? NewHospitalAddress { get; set; }
    public bool NewIsClinic { get; set; }

    // --- where MediSlot sends your earnings ---
    [Required(ErrorMessage = "Choose a payout method.")]
    public string PayoutMethod { get; set; } = "JazzCash";
    public string? PayoutBank { get; set; }    // bank code, required when PayoutMethod is Bank

    [Required(ErrorMessage = "Account holder name is required."), RegularExpression(Rules.NamePattern, ErrorMessage = Rules.NameMessage)]
    public string PayoutTitle { get; set; } = "";

    [Required(ErrorMessage = "Payout account is required."), StringLength(30)]
    public string PayoutAccount { get; set; } = "";

    public bool Declaration { get; set; }
}

public class RegisterPageVm
{
    public string Type { get; set; } = "Patient";     // Patient / Doctor (which tab is open)
    public RegisterVm Patient { get; set; } = new();
    public DoctorRegisterVm Doctor { get; set; } = new();
    public List<Specialty> Specialties { get; set; } = new();
    public List<Hospital> Hospitals { get; set; } = new();
}

// ---------------- patient side ----------------
public class HomeVm
{
    public List<Specialty> Specialties { get; set; } = new();
    public List<Doctor> TopDoctors { get; set; } = new();
    public List<(Hospital Hospital, int Doctors)> Hospitals { get; set; } = new();
    public List<Review> Reviews { get; set; } = new();
    public int DoctorCount { get; set; }
    public int HospitalCount { get; set; }
    public int ReviewCount { get; set; }
}

public class DoctorFilter
{
    public string? Q { get; set; }
    public int? SpecialtyId { get; set; }
    public int? HospitalId { get; set; }
    public bool AvailableToday { get; set; }
    public string Sort { get; set; } = "rating";
    public int Page { get; set; } = 1;
}

public record SlotChip(int Id, DateTime Start, string Place);

public class DoctorCardVm
{
    public Doctor Doctor { get; set; } = null!;
    public List<SlotChip> NextSlots { get; set; } = new();
}

public class DoctorListVm
{
    public List<DoctorCardVm> Doctors { get; set; } = new();
    public DoctorFilter Filter { get; set; } = new();
    public int Total { get; set; }
    public int Pages { get; set; }
    public List<Specialty> Specialties { get; set; } = new();
    public List<Hospital> Hospitals { get; set; } = new();
}

public class DayOption
{
    public DateTime Date { get; set; }
    public int FreeSlots { get; set; }
}

public class DoctorDetailsVm
{
    public Doctor Doctor { get; set; } = null!;
    public DateTime SelectedDate { get; set; }
    public List<DayOption> Days { get; set; } = new();
    public List<Slot> Slots { get; set; } = new();
    public int? SelectedSlotId { get; set; }
    public List<DoctorLocation> Locations { get; set; } = new();   // active places the doctor practises
    public int SelectedLocationId { get; set; }
    public DoctorLocation SelectedLocation => Locations.First(l => l.Id == SelectedLocationId);
    public string? Phone { get; set; }    // only when logged in
    public List<Review> Reviews { get; set; } = new();   // latest patient reviews
}

public class DashboardVm
{
    public User Patient { get; set; } = null!;
    public List<Appointment> Reschedule { get; set; } = new();   // doctor cancelled: patient must pick a new time
    public Dictionary<int, Review> Reviews { get; set; } = new(); // by appointment id
    public List<Appointment> Unpaid { get; set; } = new();
    public List<Appointment> Upcoming { get; set; } = new();
    public List<Appointment> Past { get; set; } = new();
    public int CompletedCount { get; set; }
}

public class PaymentPageVm
{
    public Appointment Appointment { get; set; } = null!;
    public int SecondsLeft { get; set; }      // how long the slot stays reserved
    public string Method { get; set; } = "JazzCash";
    public string AccountNumber { get; set; } = "";   // JazzCash / Easypaisa mobile number
    public string CnicLast6 { get; set; } = "";       // last 6 digits of the CNIC registered on that account
}

public class PaymentWaitVm
{
    public Payment Payment { get; set; } = null!;
    public Appointment Appointment { get; set; } = null!;
    public int SecondsLeft { get; set; }
    public bool Simulate { get; set; }        // demo mode: buttons stand in for the approval on the patient's phone
    public string AppName { get; set; } = "";
}

// ---------------- doctor portal ----------------
public class PortalDashboardVm
{
    public Doctor Doctor { get; set; } = null!;
    public int TodayCount { get; set; }
    public int PendingCount { get; set; }
    public int CompletedCount { get; set; }
    public int TotalEarned { get; set; }
    public List<(string Label, int Value)> Week { get; set; } = new();
    public List<Appointment> Today { get; set; } = new();
}

public class PortalAppointmentsVm
{
    public string Tab { get; set; } = "pending";
    public List<Appointment> Items { get; set; } = new();
}

public class PortalSlotsVm
{
    public Doctor Doctor { get; set; } = null!;
    public DateTime SelectedDate { get; set; }
    public List<DayOption> Days { get; set; } = new();
    public List<Slot> Slots { get; set; } = new();
}

public class PortalEarningsVm
{
    public Doctor Doctor { get; set; } = null!;
    public int Payable { get; set; }        // visit done, waiting for MediSlot to transfer
    public int PaidOut { get; set; }        // already transferred
    public int Pending { get; set; }        // paid by patients, visits still to happen
    public int TotalCommission { get; set; }
    public List<Appointment> Items { get; set; } = new();
    public List<Payout> Payouts { get; set; } = new();
}

public class PortalProfileVm
{
    [Range(10, 20000, ErrorMessage = "Fee must be between PKR 10 and 20,000.")]
    public int Fee { get; set; }
    public int SlotMinutes { get; set; }

    [Required(ErrorMessage = "Write a short introduction."), RegularExpression(Rules.AboutPattern, ErrorMessage = Rules.AboutMessage)]
    public string About { get; set; } = "";

    [Required(ErrorMessage = "Add at least one area of expertise."), StringLength(200), RegularExpression(Rules.TextPattern, ErrorMessage = Rules.TextMessage)]
    public string Expertise { get; set; } = "";

    [Required(ErrorMessage = "Mobile number is required."), RegularExpression(Rules.PhonePattern, ErrorMessage = Rules.PhoneMessage)]
    public string Phone { get; set; } = "";

    [Required(ErrorMessage = "Choose a payout method.")]
    public string PayoutMethod { get; set; } = "JazzCash";
    public string? PayoutBank { get; set; }    // bank code, required when PayoutMethod is Bank

    [Required(ErrorMessage = "Account holder name is required."), RegularExpression(Rules.NamePattern, ErrorMessage = Rules.NameMessage)]
    public string PayoutTitle { get; set; } = "";

    [Required(ErrorMessage = "Payout account is required."), StringLength(30)]
    public string PayoutAccount { get; set; } = "";
}

public class PortalProfilePageVm
{
    public Doctor Doctor { get; set; } = null!;
    public List<DoctorLocation> Locations { get; set; } = new();
    public PortalProfileVm Form { get; set; } = new();
}

// ---------------- admin ----------------
public record IntegrationStatus(string Name, bool Live, string LiveText, string SetupText);

public class AdminDashboardVm
{
    public List<IntegrationStatus> Integrations { get; set; } = new();
    public int Patients { get; set; }
    public int Doctors { get; set; }
    public int PendingDoctors { get; set; }
    public int Appointments { get; set; }
    public int FundsHeld { get; set; }          // paid by patients, visit not done yet
    public int PayoutsDue { get; set; }         // owed to doctors
    public int RefundsDue { get; set; }         // owed to patients
    public int CommissionEarned { get; set; }   // commission on completed visits
    public List<(string Label, int Value)> Last7 { get; set; } = new();
    public List<Appointment> Recent { get; set; } = new();
}

public class AdminDoctorsVm
{
    public string Tab { get; set; } = "pending";
    public List<Doctor> Items { get; set; } = new();
    public int PendingCount { get; set; }
    public int VerifiedCount { get; set; }
    public int UnverifiedCount { get; set; }
}

public class AdminDoctorReviewVm
{
    public Doctor Doctor { get; set; } = null!;
    public User? Account { get; set; }
    public int OtherDoctorsAtPlace { get; set; }
}

public class AdminPaymentsVm
{
    public string Tab { get; set; } = "held";
    public List<Appointment> Items { get; set; } = new();
    public Dictionary<int, Payment> Payments { get; set; } = new();
    public int HeldCount { get; set; }
    public int RefundCount { get; set; }
}

public class DoctorDue
{
    public Doctor Doctor { get; set; } = null!;
    public int Amount { get; set; }
    public int Count { get; set; }
}

public class AdminPayoutsVm
{
    public List<DoctorDue> Due { get; set; } = new();
    public List<Payout> History { get; set; } = new();
}

public class SettingsVm
{
    [Range(0, 50, ErrorMessage = "Commission must be between 0% and 50%.")]
    public int CommissionPercent { get; set; }
}

public class AddAdminVm
{
    [Required(ErrorMessage = "Name is required."), RegularExpression(Rules.NamePattern, ErrorMessage = Rules.NameMessage)]
    public string FullName { get; set; } = "";
    [Required(ErrorMessage = "Email is required."), StringLength(254), RegularExpression(Rules.EmailPattern, ErrorMessage = Rules.EmailMessage)]
    public string Email { get; set; } = "";
    [Required(ErrorMessage = "Mobile number is required."), RegularExpression(Rules.PhonePattern, ErrorMessage = Rules.PhoneMessage)]
    public string Phone { get; set; } = "";
    [Required(ErrorMessage = "Password is required."), StrongPassword]
    public string Password { get; set; } = "";
}

public class AdminUsersVm
{
    public string Role { get; set; } = "all";
    public List<User> Users { get; set; } = new();
    public bool CanAddAdmins { get; set; }      // only the main admin
    public bool IsMainAdmin { get; set; }
    public AddAdminVm Form { get; set; } = new();
}

public class RescheduleVm
{
    public Appointment Appointment { get; set; } = null!;
    public List<Slot> Slots { get; set; } = new();   // free slots of the same doctor on the same day
}

public class VerifyEmailVm
{
    public string Token { get; set; } = "";
    public string MaskedEmail { get; set; } = "";
    public int SecondsToResend { get; set; }
    public string? DemoCode { get; set; }   // only when no SMTP server is configured (development)
}

public class VerifyLoginOtpVm
{
    public string Token { get; set; } = "";
    public string MaskedEmail { get; set; } = "";
    public int SecondsToResend { get; set; }
    public string? DemoCode { get; set; }   // only when no SMTP server is configured (development)
}

public class ReviewFormVm
{
    public Appointment Appointment { get; set; } = null!;
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public bool IsEdit { get; set; }
}

public class PortalReviewsVm
{
    public Doctor Doctor { get; set; } = null!;
    public List<Review> Reviews { get; set; } = new();
    public int[] Counts { get; set; } = new int[6];   // index 1..5 = number of reviews with that many stars
}

// one row of the weekly schedule form (blank start and end = unused row)
public class BlockInput
{
    public int Day { get; set; }
    public TimeSpan? Start { get; set; }
    public TimeSpan? End { get; set; }
}

public class LocationCardVm
{
    public DoctorLocation Location { get; set; } = null!;
    public List<BlockInput> Rows { get; set; } = new();   // 2 rows per weekday
    public int UpcomingBooked { get; set; }               // paid appointments still to come here
}

public class PortalLocationsVm
{
    public Doctor Doctor { get; set; } = null!;
    public List<LocationCardVm> Cards { get; set; } = new();
    public List<Hospital> Hospitals { get; set; } = new();   // hospitals / clinics the doctor can still add
    public LocationCardVm NewCard { get; set; } = new();
    public int NewHospitalId { get; set; } = -1;
    public string? NewName { get; set; }
    public string? NewAddress { get; set; }
    public bool NewIsClinic { get; set; } = true;
    public int NewSlotMinutes { get; set; } = 20;
}
