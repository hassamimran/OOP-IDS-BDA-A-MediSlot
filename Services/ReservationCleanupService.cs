namespace MediSlot.Services;

// Every minute: (1) unpaid bookings older than 15 minutes give their slot back,
// (2) WhatsApp reminders go out for appointments that start within the hour, (3) every hour the 7-day window of slots is topped up from the doctors' schedules.
public class ReservationCleanupService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    public ReservationCleanupService(IServiceScopeFactory scopes) => _scopes = scopes;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        var lastExtend = DateTime.MinValue;
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                using var scope = _scopes.CreateScope();
                try { await scope.ServiceProvider.GetRequiredService<BookingService>().ReleaseExpiredAsync(); }
                catch { /* try again next minute */ }
                try { await scope.ServiceProvider.GetRequiredService<ReminderService>().SendDueRemindersAsync(); }
                catch { /* try again next minute */ }
                if (DateTime.Now - lastExtend > TimeSpan.FromHours(1))
                {
                    try { await scope.ServiceProvider.GetRequiredService<ScheduleService>().ExtendAllAsync(); lastExtend = DateTime.Now; }
                    catch { /* try again next minute */ }
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}
