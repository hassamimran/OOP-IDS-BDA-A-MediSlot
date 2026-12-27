using MediSlot.Data;
using MediSlot.Helpers;
using MediSlot.Models;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Services;

// Sends a WhatsApp reminder to the patient AND the doctor once an appointment is within the next hour
// (so they get it between 60 and 30 minutes before the visit; a booking made later than that is reminded straight away).
// Each person is reminded once per appointment (flags on the appointment; a reschedule resets them).
public class ReminderService
{
    public const int WindowMinutes = 60;
    private readonly AppDbContext _db;
    private readonly IWhatsAppSender _wa;
    private readonly ILogger<ReminderService> _log;
    public ReminderService(AppDbContext db, IWhatsAppSender wa, ILogger<ReminderService> log) { _db = db; _wa = wa; _log = log; }

    public async Task SendDueRemindersAsync()
    {
        var now = DateTime.Now;
        var until = now.AddMinutes(WindowMinutes);
        var due = await _db.Appointments
            .Include(a => a.Slot).ThenInclude(s => s.Location).ThenInclude(l => l.Hospital).Include(a => a.Patient)
            .Include(a => a.Doctor).ThenInclude(d => d.User)
            .Include(a => a.Doctor).ThenInclude(d => d.Hospital)
            .Where(a => a.Status == AppointmentStatus.Confirmed && a.Slot.StartTime > now && a.Slot.StartTime <= until
                        && (!a.PatientReminderSent || !a.DoctorReminderSent))
            .ToListAsync();

        foreach (var a in due)
        {
            var when = $"today at {Format.Time(a.Slot.StartTime)}";

            if (!a.PatientReminderSent)
            {
                a.PatientReminderSent = true;   // set first so a failure is not retried every minute
                var phone = Rules.IsValidPhone(a.Phone) ? a.Phone : a.Patient.Phone;
                var detail = $"your appointment with {a.Doctor.FullName} ({a.Slot.Location.Hospital.Name}, {a.Slot.Location.Hospital.City})";
                await SendAsync(a, a.Patient.FullName, phone, a.Patient.FullName, detail, when);
            }
            if (!a.DoctorReminderSent)
            {
                a.DoctorReminderSent = true;
                var phone = a.Doctor.User?.Phone ?? "";
                var detail = $"your appointment with patient {a.Patient.FullName}";
                if (Rules.IsValidPhone(phone)) await SendAsync(a, a.Doctor.FullName, phone, a.Doctor.FullName, detail, when);
            }
        }
        if (due.Count > 0) await _db.SaveChangesAsync();
    }

    private async Task SendAsync(Appointment a, string recipient, string phone, string name, string detail, string when)
    {
        var res = await _wa.SendTemplateAsync(phone, new[] { name, detail, when });
        if (!res.Ok) _log.LogWarning("WhatsApp reminder to {Recipient} for appointment {Id} failed: {Info}", recipient, a.Id, res.Info);
        else if (res.Simulated) _log.LogInformation("WhatsApp reminder (simulated, WhatsApp not configured) to {Recipient}: {Detail} is {When}", recipient, detail, when);
    }
}
