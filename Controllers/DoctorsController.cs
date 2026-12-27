using MediSlot.Data;
using MediSlot.Helpers;
using MediSlot.Services;
using MediSlot.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace MediSlot.Controllers;

public class DoctorsController : Controller
{
    private readonly DoctorService _doctors;
    private readonly AppDbContext _db;

    public DoctorsController(DoctorService doctors, AppDbContext db)
    {
        _doctors = doctors;
        _db = db;
    }

    public async Task<IActionResult> Index([FromQuery] DoctorFilter f) => View(await _doctors.SearchAsync(f));

    public async Task<IActionResult> Details(int id, DateTime? date, int? slotId, int? locationId)
    {
        var vm = await _doctors.GetDetailsAsync(id, date, slotId, locationId);
        if (vm == null) return NotFound();

        if (User.Identity?.IsAuthenticated == true)
        {
            var user = await _db.Users.FindAsync(User.GetUserId());
            if (user != null) vm.Phone = user.Phone;
        }
        return View(vm);
    }
}
