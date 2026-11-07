using System.ComponentModel.DataAnnotations;
using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Messaging;
using IoTMonitoring.Shared.Models;
using IoTMonitoring.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Controllers.Api;

[ApiController]
[Route("sensors")]
[AllowAnonymous]
public class SensorsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IRabbitMqReadingPublisher _publisher;

    public SensorsController(AppDbContext db, IRabbitMqReadingPublisher publisher)
    {
        _db = db;
        _publisher = publisher;
    }

    [HttpPost]
    public async Task<IActionResult> Register([FromBody] RegisterSensorRequest request)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var code = string.IsNullOrWhiteSpace(request.SensorCode)
            ? $"SENSOR_{Guid.NewGuid():N}"[..15].ToUpperInvariant()
            : request.SensorCode.Trim();

        if (await _db.Sensors.AnyAsync(x => x.SensorCode == code))
            return Conflict(new { message = $"Cảm biến với mã '{code}' đã tồn tại." });

        var maxThreshold = request.MaxThreshold ?? request.Threshold;
        if (request.MinThreshold.HasValue && maxThreshold.HasValue && request.MinThreshold > maxThreshold)
            return BadRequest(new { message = "Ngưỡng tối thiểu không được lớn hơn ngưỡng tối đa." });

        var sensor = new Sensor
        {
            SensorCode = code,
            Name = request.Name.Trim(),
            SensorType = request.SensorType.Trim(),
            Unit = request.Unit?.Trim() ?? "",
            Location = request.Location?.Trim() ?? "",
            MinThreshold = request.MinThreshold,
            MaxThreshold = maxThreshold,
            DeviceId = request.DeviceId,
            IsActive = true,
            Status = "Offline",
            AlertStatus = "Normal",
            CreatedAt = DateTime.UtcNow
        };

        _db.Sensors.Add(sensor);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = sensor.Id }, MapSensor(sensor));
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? sensorType = null)
    {
        var query = _db.Sensors.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(sensorType))
            query = query.Where(x => x.SensorType == sensorType);

        var sensors = await query.OrderBy(x => x.Id).ToListAsync();
        return Ok(sensors.Select(MapSensor));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id)
    {
        var sensor = await FindSensorAsync(id);
        return sensor is null ? NotFound(new { message = "Không tìm thấy cảm biến." }) : Ok(MapSensor(sensor));
    }

    [HttpPost("{id}/readings")]
    public async Task<IActionResult> IngestReading(string id, [FromBody] CreateReadingRequest request)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var sensor = await FindSensorAsync(id);
        if (sensor is null || !sensor.IsActive)
            return NotFound(new { message = "Không tìm thấy cảm biến đang hoạt động." });

        var measuredAt = request.MeasuredAt ?? DateTime.UtcNow;
        if (measuredAt.Kind == DateTimeKind.Unspecified)
            measuredAt = DateTime.SpecifyKind(measuredAt, DateTimeKind.Utc);

        var message = new SensorReadingQueuedMessage(
            sensor.Id,
            sensor.SensorCode,
            request.Value,
            measuredAt);

        try
        {
            _publisher.PublishReading(message);
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "Không thể kết nối RabbitMQ để đưa dữ liệu vào hàng đợi.", detail = ex.Message });
        }

        return Accepted(new
        {
            status = "Queued",
            sensorId = sensor.Id,
            sensorCode = sensor.SensorCode,
            value = request.Value,
            measuredAt,
            minThreshold = sensor.MinThreshold,
            maxThreshold = sensor.MaxThreshold
        });
    }

    [HttpGet("{id}/readings/latest")]
    public async Task<IActionResult> GetLatestReading(string id)
    {
        var sensor = await FindSensorAsync(id);
        if (sensor is null)
            return NotFound(new { message = "Không tìm thấy cảm biến." });

        var latest = await _db.SensorMeasurements.AsNoTracking()
            .Where(x => x.SensorId == sensor.Id)
            .OrderByDescending(x => x.MeasuredAt)
            .FirstOrDefaultAsync();

        if (latest is null)
            return NotFound(new { message = "Chưa có dữ liệu đo cho cảm biến này." });

        return Ok(MapMeasurement(sensor, latest));
    }

    [HttpGet("{id}/readings")]
    public async Task<IActionResult> GetReadingsHistory(
        string id,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100)
    {
        var sensor = await FindSensorAsync(id);
        if (sensor is null)
            return NotFound(new { message = "Không tìm thấy cảm biến." });

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 1000);

        var query = _db.SensorMeasurements.AsNoTracking()
            .Where(x => x.SensorId == sensor.Id);

        if (from.HasValue)
            query = query.Where(x => x.MeasuredAt >= from.Value);
        if (to.HasValue)
            query = query.Where(x => x.MeasuredAt <= to.Value);

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.MeasuredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new
        {
            sensorId = sensor.Id,
            sensorCode = sensor.SensorCode,
            sensorName = sensor.Name,
            sensorType = sensor.SensorType,
            unit = sensor.Unit,
            minThreshold = sensor.MinThreshold,
            maxThreshold = sensor.MaxThreshold,
            total,
            page,
            pageSize,
            items = items.Select(m => MapMeasurement(sensor, m))
        });
    }

    private async Task<Sensor?> FindSensorAsync(string id)
    {
        if (int.TryParse(id, out var numericId))
        {
            var byId = await _db.Sensors.AsNoTracking().FirstOrDefaultAsync(x => x.Id == numericId);
            if (byId is not null)
                return byId;
        }

        return await _db.Sensors.AsNoTracking().FirstOrDefaultAsync(x => x.SensorCode == id);
    }

    private static object MapSensor(Sensor s) => new
    {
        id = s.Id,
        sensorCode = s.SensorCode,
        name = s.Name,
        sensorType = s.SensorType,
        unit = s.Unit,
        location = s.Location,
        minThreshold = s.MinThreshold,
        maxThreshold = s.MaxThreshold,
        status = s.Status,
        alertStatus = s.AlertStatus,
        lastValue = s.LastValue,
        lastMeasuredAt = s.LastMeasuredAt,
        isActive = s.IsActive,
        deviceId = s.DeviceId,
        createdAt = s.CreatedAt
    };

    private static object MapMeasurement(Sensor s, SensorMeasurement m) => new
    {
        id = m.Id,
        sensorId = s.Id,
        sensorCode = s.SensorCode,
        sensorName = s.Name,
        sensorType = s.SensorType,
        unit = s.Unit,
        location = s.Location,
        measuredAt = m.MeasuredAt,
        value = m.Value,
        minThreshold = m.ThresholdMin,
        maxThreshold = m.ThresholdMax,
        alertStatus = m.AlertStatus,
        isAlert = m.IsAlert,
        alertMessage = m.AlertMessage
    };
}

public class RegisterSensorRequest
{
    [MaxLength(50)] public string? SensorCode { get; set; }
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [Required, MaxLength(50)] public string SensorType { get; set; } = "";
    [MaxLength(20)] public string? Unit { get; set; }
    [MaxLength(100)] public string? Location { get; set; }
    public decimal? MinThreshold { get; set; }
    public decimal? MaxThreshold { get; set; }
    public decimal? Threshold { get; set; }
    public int? DeviceId { get; set; }
}

public class CreateReadingRequest
{
    [Required] public decimal Value { get; set; }
    public DateTime? MeasuredAt { get; set; }
}
