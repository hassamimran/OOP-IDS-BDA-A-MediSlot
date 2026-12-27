using MediSlot.Data;
using MediSlot.Models;
using MediSlot.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Default")));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/Login";
        o.ExpireTimeSpan = TimeSpan.FromDays(7);
        o.SlidingExpiration = true;
        o.Cookie.Name = ".MediSlot.Auth";
        o.Cookie.HttpOnly = true;                                   // JavaScript cannot read the login cookie
        o.Cookie.SameSite = SameSiteMode.Lax;                       // blocks cross-site form posts
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;   // use Always once the site runs on https
    });

builder.Services.AddMemoryCache();

builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<IPaymentGateway, SimulatedPaymentGateway>();   // swap for a real JazzCash / Easypaisa / bank gateway in production
builder.Services.AddScoped<ScheduleService>();
builder.Services.AddScoped<SignupOtpService>();
builder.Services.AddScoped<LoginOtpService>();
builder.Services.AddScoped<ReviewService>();
builder.Services.AddScoped<ReminderService>();
builder.Services.AddHttpClient();

// e-mail: real SMTP when Email:Host is set, otherwise the code is printed in the console (development)
if (!string.IsNullOrWhiteSpace(builder.Configuration["Email:Host"])) builder.Services.AddScoped<IMailSender, SmtpMailSender>();
else builder.Services.AddScoped<IMailSender, ConsoleMailSender>();

// WhatsApp: real Cloud API when both values are set, otherwise reminders are only recorded in the admin's message log
if (!string.IsNullOrWhiteSpace(builder.Configuration["WhatsApp:AccessToken"]) && !string.IsNullOrWhiteSpace(builder.Configuration["WhatsApp:PhoneNumberId"]))
    builder.Services.AddScoped<IWhatsAppSender, WhatsAppCloudSender>();
else builder.Services.AddScoped<IWhatsAppSender, SimulatedWhatsAppSender>();
builder.Services.AddSingleton<LicenseStorage>();
builder.Services.AddHostedService<ReservationCleanupService>();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 7 * 1024 * 1024);
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<DoctorService>();

var app = builder.Build();

DataCrypto.Init(app.Environment.ContentRootPath);   // key for CNIC numbers and ID documents

// Create the SQLite database and fill it with dummy data on first run
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    DbSeeder.Seed(db, scope.ServiceProvider.GetRequiredService<LicenseStorage>());
    scope.ServiceProvider.GetRequiredService<ScheduleService>().ExtendAllAsync().GetAwaiter().GetResult();   // fill the next 7 days from every doctor's schedule

}

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.Run();
