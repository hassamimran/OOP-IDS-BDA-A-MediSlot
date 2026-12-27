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
public class ReviewsController : Controller
{
    private readonly AppDbContext _db;
    private readonly ReviewService _reviews;
    public ReviewsController(AppDbContext db, ReviewService reviews) { _db = db; _reviews = reviews; }

    private Task<Appointment?> Mine(int id) => _db.Appointments
        .Include(a => a.Slot).Include(a => a.Doctor).ThenInclude(d => d.Specialty)
        .FirstOrDefaultAsync(a => a.Id == id && a.PatientId == User.GetUserId());

    // rate a completed visit (or change an earlier review)
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var appt = await Mine(id);
        if (appt == null) return NotFound();
        if (appt.Status != AppointmentStatus.Completed)
        {
            TempData["Error"] = "You can review an appointment after the doctor marks it completed.";
            return RedirectToAction("Index", "Appointments");
        }
        var existing = await _reviews.GetAsync(id);
        return View(new ReviewFormVm { Appointment = appt, Rating = existing?.Rating ?? 0, Comment = existing?.Comment, IsEdit = existing != null });
    }

    [HttpPost]
    public async Task<IActionResult> Edit(int id, int rating, string? comment)
    {
        var appt = await Mine(id);
        if (appt == null) return NotFound();

        comment = Rules.Clean(comment);
        if (rating < 1 || rating > 5) ModelState.AddModelError("rating", "Please choose 1 to 5 stars.");
        if (comment.Length > 500) ModelState.AddModelError("comment", "Your review can be at most 500 characters.");
        if (comment.Contains('<') || comment.Contains('>')) ModelState.AddModelError("comment", "Your review cannot contain < or >.");
        if (!ModelState.IsValid)
            return View(new ReviewFormVm { Appointment = appt, Rating = rating, Comment = comment, IsEdit = await _reviews.GetAsync(id) != null });

        var (ok, message) = await _reviews.SaveAsync(User.GetUserId(), id, rating, comment.Length == 0 ? null : comment);
        TempData[ok ? "Success" : "Error"] = message;
        return RedirectToAction("Index", "Appointments");
    }
}
