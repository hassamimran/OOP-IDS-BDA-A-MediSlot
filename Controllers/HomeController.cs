using MediSlot.Data;
using MediSlot.Models;
using MediSlot.Services;
using MediSlot.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Controllers;

public class HomeController : Controller
{
    private readonly AppDbContext _db;
    private readonly DoctorService _doctors;
    public HomeController(AppDbContext db, DoctorService doctors) { _db = db; _doctors = doctors; }

    public async Task<IActionResult> Index()
    {
        var listed = _doctors.Listed();
        var places = await _db.Hospitals.Include(h => h.Locations).ThenInclude(l => l.Doctor)
            .Where(h => h.IsApproved && h.Locations.Any(l => l.IsActive && l.Doctor.Status == VerificationStatus.Verified)).OrderBy(h => h.Name).ToListAsync();

        return View(new HomeVm
        {
            Specialties = await _db.Specialties.Include(s => s.Doctors).OrderBy(s => s.Name).ToListAsync(),
            TopDoctors = await listed.Include(d => d.Hospital).Include(d => d.Specialty)
                .OrderByDescending(d => d.Rating).ThenByDescending(d => d.ReviewCount).Take(4).ToListAsync(),
            Hospitals = places.Select(h => (h, h.Locations.Where(l => l.IsActive && l.Doctor.Status == VerificationStatus.Verified).Select(l => l.DoctorId).Distinct().Count())).ToList(),
            Reviews = await _db.Reviews.Include(r => r.Patient).Include(r => r.Doctor)
                .Where(r => r.Comment != null).OrderByDescending(r => r.CreatedAt).Take(3).ToListAsync(),
            DoctorCount = await listed.CountAsync(),
            HospitalCount = places.Count,
            ReviewCount = await _db.Reviews.CountAsync()
        });
    }
}
