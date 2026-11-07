using IoTMonitoring.Shared.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Controllers.Api;

[ApiController, Route("api/sensor-data"), Authorize]
public class SensorDataApiController : ControllerBase
{
    private readonly AppDbContext _db;
    public SensorDataApiController(AppDbContext db) => _db = db;

    [HttpGet("latest")]
    public async Task<IActionResult> Latest([FromQuery] string? deviceId)
    {
        var query = _db.SensorReadings.AsNoTracking().Include(x => x.Device).AsQueryable();
        if (!string.IsNullOrWhiteSpace(deviceId))
            query = query.Where(x => x.Device!.DeviceCode == deviceId);
        var items = await query.OrderByDescending(x => x.RecordedAt).Take(100).ToListAsync();
        return Ok(items);
    }

    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] string? deviceId, [FromQuery] DateTime? from,
        [FromQuery] DateTime? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var query = _db.SensorReadings.AsNoTracking().Include(x => x.Device).AsQueryable();
        if (!string.IsNullOrWhiteSpace(deviceId))
            query = query.Where(x => x.Device!.DeviceCode == deviceId);
        if (from.HasValue) query = query.Where(x => x.RecordedAt >= from.Value);
        if (to.HasValue) query = query.Where(x => x.RecordedAt <= to.Value);
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.RecordedAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { total, page, pageSize, items });
    }

    [HttpGet("statistics")]
    public async Task<IActionResult> Statistics([FromQuery] string? deviceId)
    {
        var query = _db.SensorReadings.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(deviceId))
            query = query.Where(x => x.Device!.DeviceCode == deviceId);
        var items = await query.OrderBy(x => x.RecordedAt).Take(500).ToListAsync();
        if (items.Count == 0) return Ok(new { averageTemperature = 0, averageHumidity = 0,
            maxTemperature = 0, minTemperature = 0, maxHumidity = 0, minHumidity = 0 });
        return Ok(new
        {
            averageTemperature = items.Average(x => x.Temperature),
            averageHumidity = items.Average(x => x.Humidity),
            maxTemperature = items.Max(x => x.Temperature),
            minTemperature = items.Min(x => x.Temperature),
            maxHumidity = items.Max(x => x.Humidity),
            minHumidity = items.Min(x => x.Humidity)
        });
    }
}
