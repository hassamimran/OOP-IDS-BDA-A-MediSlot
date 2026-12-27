using MediSlot.Data;
using MediSlot.Models;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Services;

public class ReviewService
{
    private readonly AppDbContext _db;
    public ReviewService(AppDbContext db) => _db = db;

    public Task<Review?> GetAsync(int appointmentId) => _db.Reviews.FirstOrDefaultAsync(r => r.AppointmentId == appointmentId);

    // Creates or updates the patient's review of a COMPLETED visit and keeps the doctor's star average up to date.
    // The doctor's Rating / ReviewCount keep any earlier (demo) ratings and add real ones on top.
    public async Task<(bool Ok, string Message)> SaveAsync(int patientId, int appointmentId, int rating, string? comment)
    {
        if (rating < 1 || rating > 5) return (false, "Choose 1 to 5 stars.");
        var appt = await _db.Appointments.Include(a => a.Doctor)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.PatientId == patientId);
        if (appt == null) return (false, "Appointment not found.");
        if (appt.Status != AppointmentStatus.Completed) return (false, "You can review an appointment after the doctor marks it completed.");

        var doc = appt.Doctor;
        var existing = await _db.Reviews.FirstOrDefaultAsync(r => r.AppointmentId == appointmentId);
        if (existing == null)
        {
            var total = doc.Rating * doc.ReviewCount + rating;
            doc.ReviewCount++;
            doc.Rating = total / doc.ReviewCount;
            _db.Reviews.Add(new Review { AppointmentId = appointmentId, DoctorId = doc.Id, PatientId = patientId, Rating = rating, Comment = comment });
        }
        else
        {
            if (doc.ReviewCount > 0) doc.Rating = (doc.Rating * doc.ReviewCount - existing.Rating + rating) / doc.ReviewCount;
            existing.Rating = rating;
            existing.Comment = comment;
            existing.UpdatedAt = DateTime.Now;
        }
        await _db.SaveChangesAsync();
        return (true, existing == null ? "Thank you for your review!" : "Your review was updated.");
    }
}
