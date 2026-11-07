using IoTMonitoring.Shared.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Controllers;

[Authorize]
public class DashboardController : Controller
{
    private readonly AppDbContext _db;
    public DashboardController(AppDbContext db) => _db = db;

    public async Task<IActionResult> Index()
    {
        var cutoff = DateTime.UtcNow.AddSeconds(-15);
        var devices = await _db.Devices.AsNoTracking().ToListAsync();
        foreach (var device in devices)
        {
            device.Status = device.LastSeenAt.HasValue && device.LastSeenAt.Value >= cutoff ? "Online" : "Offline";
        }
        var readings = await _db.SensorReadings.AsNoTracking()
            .Where(x => x.RecordedAt >= DateTime.UtcNow.AddMinutes(-30))
            .OrderBy(x => x.RecordedAt).Include(x => x.Device).ToListAsync();
        var latest = await _db.SensorReadings.AsNoTracking()
            .Include(x => x.Device).OrderByDescending(x => x.RecordedAt).Take(100).ToListAsync();
        ViewBag.Devices = devices;
        ViewBag.Readings = readings;
        ViewBag.Latest = latest;
        ViewBag.Alerts = await _db.Alerts.AsNoTracking().Include(x => x.Device)
            .OrderByDescending(x => x.TriggeredAt).Take(5).ToListAsync();
        ViewBag.Unresolved = await _db.Alerts.CountAsync(x => x.Status == "Open");
        return View();
    }

    public async Task<IActionResult> Devices() => View(await _db.Devices.AsNoTracking().OrderBy(x => x.DeviceCode).ToListAsync());
    public async Task<IActionResult> Monitor(string? deviceId)
    {
        ViewBag.Devices = await _db.Devices.AsNoTracking().OrderBy(x => x.DeviceCode).ToListAsync();
        ViewBag.Selected = deviceId;
        return View();
    }
    public IActionResult History() => View();
    public IActionResult Alerts() => View();
    public async Task<IActionResult> Settings()
    {
        ViewBag.Configurations = await _db.AlertConfigurations.AsNoTracking().Include(x => x.Device).ToListAsync();
        ViewBag.Users = await _db.Users.AsNoTracking().OrderBy(x => x.Username).ToListAsync();
        return View();
    }
}
