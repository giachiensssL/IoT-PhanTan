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
        var cutoff = DateTime.UtcNow.AddSeconds(-30);
        var sensors = await _db.Sensors.AsNoTracking().Include(x => x.Device).OrderBy(x => x.Id).ToListAsync();
        foreach (var sensor in sensors)
        {
            sensor.Status = sensor.LastMeasuredAt.HasValue && sensor.LastMeasuredAt.Value >= cutoff ? "Online" : "Offline";
        }
        var measurements = await _db.SensorMeasurements.AsNoTracking()
            .Where(x => x.MeasuredAt >= DateTime.UtcNow.AddMinutes(-30))
            .OrderBy(x => x.MeasuredAt)
            .Include(x => x.Sensor)
                .ThenInclude(s => s!.Device)
            .ToListAsync();

        ViewBag.Sensors = sensors;
        ViewBag.Measurements = measurements;
        ViewBag.Alerts = await _db.Alerts.AsNoTracking()
            .Include(x => x.Device)
            .Include(x => x.Sensor)
            .OrderByDescending(x => x.TriggeredAt)
            .Take(5)
            .ToListAsync();
        ViewBag.Unresolved = await _db.Alerts.CountAsync(x => x.Status != "Resolved");
        ViewBag.WarningCount = sensors.Count(x => x.AlertStatus == "Warning");
        ViewBag.CriticalCount = sensors.Count(x => x.AlertStatus == "Critical");
        ViewBag.TotalReadings = await _db.SensorMeasurements.CountAsync();
        return View();
    }

    public async Task<IActionResult> Sensors()
        => View(await _db.Sensors.AsNoTracking().Include(x => x.Device).OrderBy(x => x.Id).ToListAsync());

    public IActionResult Analytics() => View();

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
