namespace MediSlot.Models;

// RescheduleNeeded: the doctor cancelled a paid appointment; the patient picks a new time the same day without paying again
public enum AppointmentStatus { PendingPayment, Confirmed, Completed, Cancelled, RescheduleNeeded }

// Unpaid     : slot reserved, waiting for the patient's payment to MediSlot
// Held       : patient paid MediSlot (admin account); visit has not happened yet
// Payable    : visit completed; MediSlot owes the doctor (fee minus commission)
// PaidOut    : MediSlot has transferred the doctor's share
// RefundDue  : booking cancelled after payment; MediSlot must send the money back to the patient
// Refunded   : refund sent
public enum PaymentStatus { Unpaid, Held, Payable, PaidOut, RefundDue, Refunded }

// the approval request sent to the patient's JazzCash / Easypaisa / bank app
public enum PaymentRequestStatus { Pending, Approved, Declined }

// saved in the database as "pending", "verified" or "unverified"
public enum VerificationStatus { Pending, Verified, Unverified }

public class User
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "Patient";   // Patient / Doctor / Admin
    public bool IsActive { get; set; } = true;      // admin can suspend an account
    public bool IsSuperAdmin { get; set; }          // the main admin: the only one who can add other admins
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public class Hospital
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public string Address { get; set; } = "";
    public bool IsClinic { get; set; }               // true for a private clinic, false for a hospital
    public bool IsApproved { get; set; } = true;     // a hospital/clinic added by a new doctor stays hidden until the doctor is approved
    public List<Doctor> Doctors { get; set; } = new();           // doctors whose main place this is
    public List<DoctorLocation> Locations { get; set; } = new(); // every doctor who sits here
}

public class Specialty
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "medical_services";   // Material Symbols icon name
    public List<Doctor> Doctors { get; set; } = new();
}

public class Doctor
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Qualifications { get; set; } = "";
    public int ExperienceYears { get; set; }
    public int Fee { get; set; }
    public double Rating { get; set; }
    public int ReviewCount { get; set; }
    public int SlotMinutes { get; set; } = 30;
    public string Expertise { get; set; } = "";   // comma separated: "Migraine, Epilepsy"
    public string About { get; set; } = "";
    public int HospitalId { get; set; }
    public Hospital Hospital { get; set; } = null!;
    public int? UserId { get; set; }   // login account of the doctor
    public User? User { get; set; }
    public int SpecialtyId { get; set; }
    public Specialty Specialty { get; set; } = null!;
    public List<Slot> Slots { get; set; } = new();
    public List<DoctorLocation> Locations { get; set; } = new();   // places the doctor practises, each with its own weekly schedule

    // ---- verification (filled in when the doctor registers) ----
    public string Gender { get; set; } = "Male";           // Male / Female (must agree with the CNIC's last digit)
    public string Cnic { get; set; } = "";                 // 13 digits, no dashes (encrypted in the database)
    public string CnicHash { get; set; } = "";             // filled automatically, used to block duplicates
    public string PmdcNumber { get; set; } = "";           // e.g. 12345-P
    public DateTime PmdcExpiry { get; set; }               // "valid until" date on the PMDC certificate

    // uploaded documents (stored file names; the files are encrypted)
    public string? CnicFrontFile { get; set; }
    public string? CnicBackFile { get; set; }
    public string? PmdcCertificateFile { get; set; }

    // login details held here until the admin approves; only then is the User account created
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string? ApplicantPasswordHash { get; set; }

    public VerificationStatus Status { get; set; } = VerificationStatus.Verified;
    public string? RejectionReason { get; set; }           // admin note sent to the doctor
    public DateTime SubmittedAt { get; set; } = DateTime.Now;
    public DateTime? ReviewedAt { get; set; }

    // ---- where MediSlot sends the doctor's share ----
    public string PayoutMethod { get; set; } = "JazzCash";   // JazzCash / Easypaisa / Bank
    public string? PayoutBank { get; set; }                  // bank name, when PayoutMethod is Bank
    public string PayoutTitle { get; set; } = "";            // account holder name
    public string PayoutAccount { get; set; } = "";          // mobile number or IBAN

    public string PayoutLabel => PayoutMethod == "Bank" && !string.IsNullOrEmpty(PayoutBank) ? PayoutBank : PayoutMethod;
    public string[] ExpertiseList => Expertise.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

// a hospital or clinic where a doctor sits, with its own slot length and weekly schedule
public class DoctorLocation
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public Doctor Doctor { get; set; } = null!;
    public int HospitalId { get; set; }
    public Hospital Hospital { get; set; } = null!;
    public int SlotMinutes { get; set; } = 20;
    public bool IsActive { get; set; } = true;      // removed locations are hidden, not deleted (old appointments point to them)
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<ScheduleBlock> Blocks { get; set; } = new();
    public List<Slot> Slots { get; set; } = new();
}

// one sitting of the weekly schedule, e.g. Monday 10:00 - 14:00 at this location
public class ScheduleBlock
{
    public int Id { get; set; }
    public int DoctorLocationId { get; set; }
    public DoctorLocation Location { get; set; } = null!;
    public int Day { get; set; }                    // 0 = Sunday ... 6 = Saturday (System.DayOfWeek)
    public TimeSpan StartTime { get; set; }
    public TimeSpan EndTime { get; set; }
}

public class Slot
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public Doctor Doctor { get; set; } = null!;
    public int DoctorLocationId { get; set; }       // the hospital / clinic this slot is at
    public DoctorLocation Location { get; set; } = null!;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public bool IsBooked { get; set; }
}

public class Appointment
{
    public int Id { get; set; }
    public int PatientId { get; set; }
    public User Patient { get; set; } = null!;
    public int DoctorId { get; set; }
    public Doctor Doctor { get; set; } = null!;
    public int SlotId { get; set; }
    public Slot Slot { get; set; } = null!;
    public string Phone { get; set; } = "";
    public string? Notes { get; set; }
    public int Fee { get; set; }
    public int CommissionPercent { get; set; }   // the percentage that applied when this booking was made
    public int CommissionAmount { get; set; }    // MediSlot's cut
    public int DoctorEarning { get; set; }       // Fee - commission
    public AppointmentStatus Status { get; set; } = AppointmentStatus.PendingPayment;
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Unpaid;
    public DateTime? ReservedUntil { get; set; }  // unpaid bookings release the slot after this time
    public int? PayoutId { get; set; }
    public string? CancelledBy { get; set; }     // Patient / Doctor
    public string? CancelReason { get; set; }    // shown to the patient when the doctor cancels
    public DateTime? RescheduledFrom { get; set; } // original time, when the patient moved to a new slot
    public bool PatientReminderSent { get; set; }  // WhatsApp reminder already sent to the patient
    public bool DoctorReminderSent { get; set; }   // WhatsApp reminder already sent to the doctor
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public string Token => $"MS-{Id + 10000}";
}

// a payment request for one appointment: MediSlot asks the patient's wallet / bank app to approve the deduction
public class Payment
{
    public int Id { get; set; }
    public int AppointmentId { get; set; }
    public Appointment Appointment { get; set; } = null!;
    public int Amount { get; set; }
    public string Method { get; set; } = "";          // JazzCash / Easypaisa / Card
    public string SenderAccount { get; set; } = "";   // JazzCash / Easypaisa mobile number, or "Card ending 1234"
    public string? CnicLast6 { get; set; }            // last 6 digits of the CNIC registered on the wallet (wallet payments only)
    public string? CardLast4 { get; set; }            // the ONLY card detail kept: last 4 digits (card payments only)
    public string TransactionId { get; set; } = "";   // reference returned by the payment provider (unique)
    public PaymentRequestStatus Status { get; set; } = PaymentRequestStatus.Pending;
    public DateTime RequestedAt { get; set; } = DateTime.Now;
    public DateTime ExpiresAt { get; set; } = DateTime.Now.AddMinutes(5);   // the patient has a few minutes to approve in the app
    public DateTime PaidAt { get; set; } = DateTime.Now;                    // set when the request is approved
    public string? RefundReference { get; set; }      // filled in by the admin when a refund is sent
    public DateTime? RefundedAt { get; set; }
}

// money MediSlot transferred to a doctor (one row can cover several appointments)
public class Payout
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public Doctor Doctor { get; set; } = null!;
    public int Amount { get; set; }
    public int AppointmentCount { get; set; }
    public string Method { get; set; } = "";
    public string Account { get; set; } = "";
    public string Reference { get; set; } = "";       // transfer reference entered by the admin
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

// single row: platform settings the admin can change
public class AppSetting
{
    public int Id { get; set; }
    public int CommissionPercent { get; set; } = 12;
}


// a patient sign-up waiting for the e-mail code. The account is only created once the code is entered.
public class PendingSignup
{
    public int Id { get; set; }
    public string Token { get; set; } = "";          // random id used in the verification page address
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Salt { get; set; } = "";
    public string CodeHash { get; set; } = "";       // the 6-digit code itself is never stored
    public DateTime ExpiresAt { get; set; }
    public DateTime LastSentAt { get; set; }
    public int Attempts { get; set; }                // wrong codes entered
    public int Resends { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

// one review per completed appointment
public class Review
{
    public int Id { get; set; }
    public int AppointmentId { get; set; }
    public Appointment Appointment { get; set; } = null!;
    public int DoctorId { get; set; }
    public Doctor Doctor { get; set; } = null!;
    public int PatientId { get; set; }
    public User Patient { get; set; } = null!;
    public int Rating { get; set; }                  // 1 to 5 stars
    public string? Comment { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? UpdatedAt { get; set; }
}
