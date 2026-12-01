using IoTMonitoring.Shared.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Controllers.Api;

[ApiController, Route("api/alerts"), Authorize]
public class AlertsApiController : ControllerBase
{
    private readonly AppDbContext _db;
    public AlertsApiController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] string? status = null,
        [FromQuery] string? severity = null,
        [FromQuery] string? sensorCode = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.Alerts.AsNoTracking()
            .Include(x => x.Device)
            .Include(x => x.Sensor)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(x => x.Status == status);
        if (!string.IsNullOrWhiteSpace(severity))
            query = query.Where(x => x.Severity == severity);
        if (!string.IsNullOrWhiteSpace(sensorCode))
            query = query.Where(x => x.Sensor != null && x.Sensor.SensorCode == sensorCode);
        if (from.HasValue)
            query = query.Where(x => x.TriggeredAt >= from.Value);
        if (to.HasValue)
            query = query.Where(x => x.TriggeredAt <= to.Value);

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.TriggeredAt)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { total, page, pageSize, items });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id)
    {
        var alert = await _db.Alerts.Include(x => x.Device).Include(x => x.Sensor).FirstOrDefaultAsync(x => x.Id == id);
        return alert is null ? NotFound() : Ok(alert);
    }

    [HttpPut("{id:long}/acknowledge"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Acknowledge(long id)
    {
        var alert = await _db.Alerts.FindAsync(id);
        if (alert is null) return NotFound();
        if (alert.Status == "Open")
        {
            alert.Status = "Acknowledged";
            await _db.SaveChangesAsync();
        }
        return Ok(alert);
    }

    [HttpPut("{id:long}/resolve"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Resolve(long id, [FromBody] string? note)
    {
        var alert = await _db.Alerts.FindAsync(id);
        if (alert is null) return NotFound();
        alert.Status = "Resolved";
        alert.ResolvedAt = DateTime.UtcNow;
        alert.ResolutionNote = note;
        await _db.SaveChangesAsync();
        return Ok(alert);
    }
}
