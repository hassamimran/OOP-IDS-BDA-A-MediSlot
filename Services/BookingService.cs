using MediSlot.Data;
using MediSlot.Helpers;
using MediSlot.Models;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Services;

public record BookingResult(bool Success, string Message, Appointment? Appointment = null);

// Money flow (no wallets):
//   1. Patient picks a slot            -> slot is reserved for 15 minutes (PendingPayment / Unpaid)
//   2. Patient enters their JazzCash / Easypaisa / bank account; MediSlot sends a payment request to that app
//      and the patient approves it there -> money is deducted, appointment Confirmed, payment Held by MediSlot
//   3. Doctor marks the visit completed -> payment becomes Payable (fee minus the commission, 12% by default)
//   4. Admin transfers the doctor's share and records the reference -> PaidOut
//   Cancel after paying                -> RefundDue; admin sends the money back to the same account -> Refunded
public class BookingService
{
    public const int ReserveMinutes = 15;
    private const int MaxOpenReservations = 3;

    public const int PaymentRequestMinutes = 5;

    private readonly AppDbContext _db;
    private readonly IPaymentGateway _gateway;
    public BookingService(AppDbContext db, IPaymentGateway gateway) { _db = db; _gateway = gateway; }

    private async Task<int> CommissionPercentAsync() => (await _db.Settings.FirstOrDefaultAsync())?.CommissionPercent ?? 12;

    // unpaid reservations older than 15 minutes give the slot back
    public async Task ReleaseExpiredAsync()
    {
        var now = DateTime.Now;
        var expired = await _db.Appointments.Include(a => a.Slot)
            .Where(a => a.Status == AppointmentStatus.PendingPayment && a.ReservedUntil != null && a.ReservedUntil < now)
            .ToListAsync();
        // a doctor-cancelled booking nobody rescheduled by the end of its day turns into a refund
        var stale = (await _db.Appointments.Include(a => a.Slot).Where(a => a.Status == AppointmentStatus.RescheduleNeeded).ToListAsync())
            .Where(a => a.Slot.StartTime.Date < DateTime.Today).ToList();
        foreach (var a in stale) { a.Status = AppointmentStatus.Cancelled; a.PaymentStatus = PaymentStatus.RefundDue; }
        if (stale.Count > 0) await _db.SaveChangesAsync();

        if (expired.Count == 0) return;
        var ids = expired.Select(a => a.Id).ToList();
        var pending = await _db.Payments.Where(p => ids.Contains(p.AppointmentId) && p.Status == PaymentRequestStatus.Pending).ToListAsync();
        foreach (var p in pending) p.Status = PaymentRequestStatus.Declined;
        foreach (var a in expired)
        {
            a.Status = AppointmentStatus.Cancelled;
            a.ReservedUntil = null;
            a.Slot.IsBooked = false;
        }
        await _db.SaveChangesAsync();
    }

    // ---------------- patient: reserve the slot ----------------
    public async Task<BookingResult> StartAsync(int userId, int doctorId, int slotId, string phone, string? notes)
    {
        await ReleaseExpiredAsync();

        var user = await _db.Users.FindAsync(userId);
        if (user == null || user.Role != "Patient" || !user.IsActive) return new(false, "Only active patient accounts can book appointments.");

        var slot = await _db.Slots.Include(s => s.Location).Include(s => s.Doctor).ThenInclude(d => d.User).FirstOrDefaultAsync(s => s.Id == slotId);
        if (slot == null || slot.DoctorId != doctorId || slot.StartTime <= DateTime.Now)
            return new(false, "Please select an available time slot.");
        if (!slot.Location.IsActive) return new(false, "That location is no longer available. Please choose another time.");
        if (slot.Doctor.Status != VerificationStatus.Verified || slot.Doctor.User is { IsActive: false })
            return new(false, "This doctor is not available for booking.");

        var open = await _db.Appointments.Include(a => a.Slot)
            .Where(a => a.PatientId == userId && (a.Status == AppointmentStatus.PendingPayment || a.Status == AppointmentStatus.Confirmed))
            .ToListAsync();
        if (open.Count(a => a.Status == AppointmentStatus.PendingPayment) >= MaxOpenReservations)
            return new(false, "You have too many unpaid bookings. Please pay or cancel them first.");
        if (open.Any(a => a.Slot.StartTime < slot.EndTime && a.Slot.EndTime > slot.StartTime))
            return new(false, "You already have an appointment at this time.");

        var percent = await CommissionPercentAsync();
        var fee = slot.Doctor.Fee;
        var commission = fee * percent / 100;

        await using var tx = await _db.Database.BeginTransactionAsync();

        // Atomic claim: only one patient can flip IsBooked from false to true (prevents double booking)
        var claimed = await _db.Slots.Where(s => s.Id == slotId && !s.IsBooked)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsBooked, true));
        if (claimed == 0)
            return new(false, "Sorry, someone just booked this slot. Please choose another one.");

        var appt = new Appointment
        {
            PatientId = userId, DoctorId = slot.DoctorId, SlotId = slotId, Phone = phone, Notes = notes,
            Fee = fee, CommissionPercent = percent, CommissionAmount = commission, DoctorEarning = fee - commission,
            Status = AppointmentStatus.PendingPayment, PaymentStatus = PaymentStatus.Unpaid,
            ReservedUntil = DateTime.Now.AddMinutes(ReserveMinutes), CreatedAt = DateTime.Now
        };
        _db.Appointments.Add(appt);
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(true, "Slot reserved. Complete the payment to confirm.", appt);
    }

    // ---------------- patient: payment page ----------------
    public async Task<Appointment?> GetOwnAsync(int userId, int appointmentId)
    {
        await ReleaseExpiredAsync();
        return await _db.Appointments
            .Include(a => a.Slot).ThenInclude(s => s.Location).ThenInclude(l => l.Hospital)
            .Include(a => a.Doctor).ThenInclude(d => d.Specialty)
            .Include(a => a.Doctor).ThenInclude(d => d.Hospital)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == userId);
    }

    // Step 2 (JazzCash / Easypaisa): ask the patient's wallet app to approve the payment
    public async Task<(BookingResult Result, Payment? Payment)> RequestPaymentAsync(int userId, int appointmentId, string method, string mobile, string cnicLast6)
    {
        await ReleaseExpiredAsync();
        var appt = await _db.Appointments.FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == userId);
        if (appt == null) return (new(false, "Appointment not found."), null);
        if (appt.Status != AppointmentStatus.PendingPayment)
            return (new(false, "This reservation has expired. Please choose a slot again."), null);

        // a new request replaces any earlier one that was never approved
        var old = await _db.Payments.Where(p => p.AppointmentId == appointmentId && p.Status == PaymentRequestStatus.Pending).ToListAsync();
        foreach (var o in old) o.Status = PaymentRequestStatus.Declined;

        var reference = await _gateway.RequestPaymentAsync(method, mobile, cnicLast6, appt.Fee, appt.Token);
        var expires = DateTime.Now.AddMinutes(PaymentRequestMinutes);
        if (appt.ReservedUntil != null && appt.ReservedUntil < expires) expires = appt.ReservedUntil.Value;

        var payment = new Payment
        {
            AppointmentId = appt.Id, Amount = appt.Fee, Method = method, SenderAccount = mobile, CnicLast6 = cnicLast6,
            TransactionId = reference, Status = PaymentRequestStatus.Pending, RequestedAt = DateTime.Now, ExpiresAt = expires
        };
        _db.Payments.Add(payment);
        await _db.SaveChangesAsync();
        return (new(true, "Payment request sent."), payment);
    }

    // Step 2 (card): charge the card right away. The card number, expiry and CVV are used for this call only; just the last 4 digits are kept.
    public async Task<BookingResult> PayByCardAsync(int userId, int appointmentId, string cardNumber, int expMonth, int expYear, string cvv)
    {
        await ReleaseExpiredAsync();
        var appt = await _db.Appointments.FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == userId);
        if (appt == null) return new(false, "Appointment not found.");
        if (appt.Status != AppointmentStatus.PendingPayment)
            return new(false, "This reservation has expired. Please choose a slot again.");

        var charge = await _gateway.ChargeCardAsync(cardNumber, expMonth, expYear, cvv, appt.Fee, appt.Token);
        if (!charge.Ok) return new(false, charge.Error ?? "The payment could not be completed.");

        var last4 = cardNumber[^4..];
        foreach (var o in await _db.Payments.Where(p => p.AppointmentId == appointmentId && p.Status == PaymentRequestStatus.Pending).ToListAsync())
            o.Status = PaymentRequestStatus.Declined;
        _db.Payments.Add(new Payment
        {
            AppointmentId = appt.Id, Amount = appt.Fee, Method = "Card", SenderAccount = "Card ending " + last4, CardLast4 = last4,
            TransactionId = charge.Reference, Status = PaymentRequestStatus.Approved, RequestedAt = DateTime.Now, PaidAt = DateTime.Now, ExpiresAt = DateTime.Now
        });
        appt.Status = AppointmentStatus.Confirmed;
        appt.PaymentStatus = PaymentStatus.Held;
        appt.ReservedUntil = null;
        await _db.SaveChangesAsync();
        return new(true, "Payment successful. Appointment confirmed!", appt);
    }

    public async Task<Payment?> GetOwnPaymentAsync(int userId, int paymentId)
    {
        await ReleaseExpiredAsync();
        return await _db.Payments.Include(p => p.Appointment).ThenInclude(a => a.Doctor)
            .Include(p => p.Appointment).ThenInclude(a => a.Slot).ThenInclude(s => s.Location).ThenInclude(l => l.Hospital)
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.Appointment.PatientId == userId);
    }

    // Called when the provider reports the patient's decision (webhook in production, demo buttons in simulation).
    // Approved -> money is deducted, the appointment is Confirmed and the payment is Held by MediSlot.
    public async Task<BookingResult> ResolvePaymentAsync(int paymentId, bool approved)
    {
        await ReleaseExpiredAsync();
        var pay = await _db.Payments.Include(p => p.Appointment).FirstOrDefaultAsync(p => p.Id == paymentId);
        if (pay == null) return new(false, "Payment not found.");
        if (pay.Status != PaymentRequestStatus.Pending) return new(pay.Status == PaymentRequestStatus.Approved, "This request was already answered.");

        var appt = pay.Appointment;
        if (!approved || pay.ExpiresAt < DateTime.Now || appt.Status != AppointmentStatus.PendingPayment)
        {
            pay.Status = PaymentRequestStatus.Declined;
            await _db.SaveChangesAsync();
            return new(false, approved ? "The request expired before it was approved." : "The payment was declined.");
        }

        pay.Status = PaymentRequestStatus.Approved;
        pay.PaidAt = DateTime.Now;
        appt.Status = AppointmentStatus.Confirmed;
        appt.PaymentStatus = PaymentStatus.Held;   // the money sits with MediSlot until the visit is done
        appt.ReservedUntil = null;
        await _db.SaveChangesAsync();
        return new(true, "Payment approved. Appointment confirmed!", appt);
    }

    // ---------------- patient: give up an UNPAID reservation ----------------
    // Paid appointments cannot be cancelled by the patient. Only the doctor can cancel them (see DoctorCancelAsync).
    public async Task<BookingResult> CancelAsync(int userId, int appointmentId)
    {
        var appt = await _db.Appointments.Include(a => a.Slot)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == userId);

        if (appt == null) return new(false, "Appointment not found.");
        if (appt.Status != AppointmentStatus.PendingPayment)
            return new(false, "Paid appointments cannot be cancelled by the patient. Please contact your doctor.");

        foreach (var p in await _db.Payments.Where(p => p.AppointmentId == appointmentId && p.Status == PaymentRequestStatus.Pending).ToListAsync())
            p.Status = PaymentRequestStatus.Declined;
        appt.Status = AppointmentStatus.Cancelled;
        appt.CancelledBy = "Patient";
        appt.ReservedUntil = null;
        appt.Slot.IsBooked = false;   // slot becomes available again
        await _db.SaveChangesAsync();
        return new(true, "Booking cancelled.");
    }

    // ---------------- doctor: cancel a paid appointment ----------------
    // The payment stays with MediSlot. The patient chooses a new time on the same day without paying again.
    // The cancelled slot stays closed so nobody else books a doctor who cannot attend.
    public async Task<BookingResult> DoctorCancelAsync(int doctorId, int appointmentId, string reason)
    {
        var appt = await _db.Appointments.Include(a => a.Slot).Include(a => a.Patient)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.DoctorId == doctorId);
        if (appt == null) return new(false, "Appointment not found.");
        if (appt.Status != AppointmentStatus.Confirmed || appt.PaymentStatus != PaymentStatus.Held)
            return new(false, "Only paid, confirmed appointments can be cancelled.");
        if (appt.Slot.StartTime <= DateTime.Now)
            return new(false, "The visit time has started. Mark it completed instead.");

        appt.Status = AppointmentStatus.RescheduleNeeded;
        appt.CancelledBy = "Doctor";
        appt.CancelReason = reason;
        await _db.SaveChangesAsync();
        return new(true, $"Appointment {appt.Token} cancelled. {appt.Patient.FullName} can now pick a new time on the same day, with no new payment.");
    }

    // ---------------- patient: reschedule after the doctor cancelled ----------------
    private async Task<List<Slot>> FreeSlotsSameDayAsync(Appointment appt)
    {
        var day = appt.Slot.StartTime.Date;
        var next = day.AddDays(1);
        var now = DateTime.Now;
        return await _db.Slots.Include(s => s.Location).ThenInclude(l => l.Hospital)
            .Where(s => s.DoctorId == appt.DoctorId && !s.IsBooked && s.StartTime > now && s.StartTime >= day && s.StartTime < next && s.Location.IsActive)
            .OrderBy(s => s.StartTime).ToListAsync();
    }

    public async Task<(Appointment? Appointment, List<Slot> Slots)> GetRescheduleAsync(int userId, int appointmentId)
    {
        await ReleaseExpiredAsync();
        var appt = await _db.Appointments.Include(a => a.Slot).ThenInclude(s => s.Location).ThenInclude(l => l.Hospital)
            .Include(a => a.Doctor).ThenInclude(d => d.Specialty)
            .Include(a => a.Doctor).ThenInclude(d => d.Hospital)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == userId && a.Status == AppointmentStatus.RescheduleNeeded);
        return appt == null ? (null, new List<Slot>()) : (appt, await FreeSlotsSameDayAsync(appt));
    }

    public async Task<BookingResult> RescheduleAsync(int userId, int appointmentId, int slotId)
    {
        await ReleaseExpiredAsync();
        var appt = await _db.Appointments.Include(a => a.Slot)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == userId && a.Status == AppointmentStatus.RescheduleNeeded);
        if (appt == null) return new(false, "This appointment does not need rescheduling.");

        var slot = await _db.Slots.FirstOrDefaultAsync(s => s.Id == slotId);
        if (slot == null || slot.DoctorId != appt.DoctorId || slot.StartTime.Date != appt.Slot.StartTime.Date || slot.StartTime <= DateTime.Now)
            return new(false, "Please choose one of the available times on the same day.");

        var clash = await _db.Appointments.Include(a => a.Slot).AnyAsync(a => a.PatientId == userId && a.Id != appointmentId
            && (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.PendingPayment)
            && a.Slot.StartTime < slot.EndTime && a.Slot.EndTime > slot.StartTime);
        if (clash) return new(false, "You already have another appointment at that time.");

        await using var tx = await _db.Database.BeginTransactionAsync();
        var claimed = await _db.Slots.Where(s => s.Id == slotId && !s.IsBooked)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsBooked, true));
        if (claimed == 0) return new(false, "Sorry, someone just booked that time. Please choose another one.");

        slot.IsBooked = true;
        appt.RescheduledFrom = appt.Slot.StartTime;
        appt.Slot = slot;                       // the old slot stays closed
        appt.Status = AppointmentStatus.Confirmed;
        appt.CancelledBy = null;
        appt.CancelReason = null;
        appt.PatientReminderSent = false;       // remind both people again for the new time
        appt.DoctorReminderSent = false;
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(true, "Your appointment has been rescheduled. No new payment is needed.", appt);
    }

    // the patient chose a refund instead of a new time (offered next to the free slots whenever the doctor cancelled)
    public async Task<BookingResult> RefundInsteadAsync(int userId, int appointmentId)
    {
        await ReleaseExpiredAsync();
        var appt = await _db.Appointments.Include(a => a.Slot)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == userId && a.Status == AppointmentStatus.RescheduleNeeded);
        if (appt == null) return new(false, "This appointment does not need rescheduling.");

        appt.Status = AppointmentStatus.Cancelled;
        appt.PaymentStatus = PaymentStatus.RefundDue;
        await _db.SaveChangesAsync();
        return new(true, $"Refund requested. MediSlot will send {Format.Pkr(appt.Fee)} back to the account you paid from.");
    }

    // ---------------- doctor: visit done ----------------
    public async Task<BookingResult> CompleteAsync(int doctorId, int appointmentId)
    {
        var appt = await _db.Appointments.Include(a => a.Slot)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.DoctorId == doctorId);
        if (appt == null) return new(false, "Appointment not found.");
        if (appt.Status != AppointmentStatus.Confirmed || appt.PaymentStatus != PaymentStatus.Held)
            return new(false, "Only paid, confirmed appointments can be completed.");
        if (appt.Slot.StartTime > DateTime.Now)
            return new(false, "You can complete an appointment only once its time has started.");

        appt.Status = AppointmentStatus.Completed;
        appt.PaymentStatus = PaymentStatus.Payable;   // MediSlot now owes the doctor
        await _db.SaveChangesAsync();
        return new(true, $"Marked as completed. {Format.Pkr(appt.DoctorEarning)} will be paid to you by MediSlot (fee minus {appt.CommissionPercent}% commission).");
    }

    // ---------------- admin ----------------
    public async Task<BookingResult> MarkRefundedAsync(int appointmentId, string reference)
    {
        var appt = await _db.Appointments.FirstOrDefaultAsync(a => a.Id == appointmentId);
        if (appt == null || appt.PaymentStatus != PaymentStatus.RefundDue) return new(false, "No refund is due for this booking.");
        var pay = await _db.Payments.FirstOrDefaultAsync(p => p.AppointmentId == appointmentId && p.Status == PaymentRequestStatus.Approved);
        appt.PaymentStatus = PaymentStatus.Refunded;
        if (pay != null) { pay.RefundReference = reference; pay.RefundedAt = DateTime.Now; }
        await _db.SaveChangesAsync();
        return new(true, $"Refund of {Format.Pkr(appt.Fee)} recorded for {appt.Token}.");
    }

    // admin transfers everything owed to one doctor in a single payout
    public async Task<BookingResult> PayDoctorAsync(int doctorId, string reference)
    {
        var doctor = await _db.Doctors.FindAsync(doctorId);
        if (doctor == null) return new(false, "Doctor not found.");
        var due = await _db.Appointments.Where(a => a.DoctorId == doctorId && a.PaymentStatus == PaymentStatus.Payable).ToListAsync();
        if (due.Count == 0) return new(false, "Nothing is payable to this doctor right now.");

        await using var tx = await _db.Database.BeginTransactionAsync();
        var payout = new Payout
        {
            DoctorId = doctorId, Amount = due.Sum(a => a.DoctorEarning), AppointmentCount = due.Count,
            Method = doctor.PayoutLabel, Account = doctor.PayoutAccount, Reference = reference, CreatedAt = DateTime.Now
        };
        _db.Payouts.Add(payout);
        await _db.SaveChangesAsync();
        foreach (var a in due) { a.PaymentStatus = PaymentStatus.PaidOut; a.PayoutId = payout.Id; }
        await _db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(true, $"{Format.Pkr(payout.Amount)} paid to {doctor.FullName} for {due.Count} appointment(s).");
    }
}
