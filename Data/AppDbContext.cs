using MediSlot.Models;
using MediSlot.Services;
using Microsoft.EntityFrameworkCore;

namespace MediSlot.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Hospital> Hospitals => Set<Hospital>();
    public DbSet<Specialty> Specialties => Set<Specialty>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Payout> Payouts => Set<Payout>();
    public DbSet<AppSetting> Settings => Set<AppSetting>();
    public DbSet<PendingSignup> PendingSignups => Set<PendingSignup>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<DoctorLocation> DoctorLocations => Set<DoctorLocation>();
    public DbSet<ScheduleBlock> ScheduleBlocks => Set<ScheduleBlock>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(u => u.Email).IsUnique();
        b.Entity<Slot>().HasIndex(s => new { s.DoctorId, s.StartTime });

        // one PMDC number / CNIC / payment reference can only belong to one doctor / payment
        // rejected ("unverified") applications do not block, so a doctor can apply again
        b.Entity<Doctor>().HasIndex(d => d.PmdcNumber).IsUnique().HasFilter("Status <> 'unverified'");
        b.Entity<Doctor>().HasIndex(d => d.CnicHash).IsUnique().HasFilter("Status <> 'unverified'");
        b.Entity<Doctor>().HasIndex(d => d.Email).IsUnique().HasFilter("Status = 'pending'");
        b.Entity<Doctor>().Property(d => d.Cnic).HasConversion(v => DataCrypto.EncryptText(v), v => DataCrypto.DecryptText(v));
        b.Entity<Payment>().HasIndex(p => p.TransactionId).IsUnique();
        b.Entity<PendingSignup>().HasIndex(x => x.Token).IsUnique();
        b.Entity<DoctorLocation>().HasIndex(l => new { l.DoctorId, l.HospitalId }).IsUnique();   // a doctor is listed once per hospital / clinic
        b.Entity<DoctorLocation>().HasOne(l => l.Doctor).WithMany(d => d.Locations).HasForeignKey(l => l.DoctorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DoctorLocation>().HasOne(l => l.Hospital).WithMany(h => h.Locations).HasForeignKey(l => l.HospitalId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ScheduleBlock>().HasOne(x => x.Location).WithMany(l => l.Blocks).HasForeignKey(x => x.DoctorLocationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Slot>().HasOne(s => s.Location).WithMany(l => l.Slots).HasForeignKey(s => s.DoctorLocationId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Review>().HasIndex(r => r.AppointmentId).IsUnique();   // one review per appointment
        b.Entity<Review>().HasOne(r => r.Appointment).WithMany().HasForeignKey(r => r.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Review>().HasOne(r => r.Doctor).WithMany().HasForeignKey(r => r.DoctorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Review>().HasOne(r => r.Patient).WithMany().HasForeignKey(r => r.PatientId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<Doctor>().HasOne(d => d.User).WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.SetNull);

        // an appointment must never silently delete its patient / doctor / slot
        b.Entity<Appointment>().HasOne(a => a.Patient).WithMany().HasForeignKey(a => a.PatientId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appointment>().HasOne(a => a.Doctor).WithMany().HasForeignKey(a => a.DoctorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Appointment>().HasOne(a => a.Slot).WithMany().HasForeignKey(a => a.SlotId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Payment>().HasOne(p => p.Appointment).WithMany().HasForeignKey(p => p.AppointmentId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Payout>().HasOne(p => p.Doctor).WithMany().HasForeignKey(p => p.DoctorId).OnDelete(DeleteBehavior.Restrict);

        // store enums as readable text in the database
        b.Entity<Appointment>().Property(a => a.Status).HasConversion<string>();
        b.Entity<Appointment>().Property(a => a.PaymentStatus).HasConversion<string>();
        b.Entity<Payment>().Property(x => x.Status).HasConversion<string>();
        b.Entity<Doctor>().Property(d => d.Status).HasConversion(v => v.ToString().ToLower(), v => Enum.Parse<VerificationStatus>(v, true));
    }

    private void HashCnics()
    {
        foreach (var e in ChangeTracker.Entries<Doctor>().Where(e => e.State is EntityState.Added or EntityState.Modified))
            e.Entity.CnicHash = DataCrypto.Hash(e.Entity.Cnic);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) { HashCnics(); return base.SaveChanges(acceptAllChangesOnSuccess); }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        HashCnics();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }
}
