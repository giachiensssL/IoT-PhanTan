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
    private readonly ISensorService _sensorService;

    public SensorsController(
        AppDbContext db,
        IRabbitMqReadingPublisher publisher,
        ISensorService? sensorService = null)
    {
        _db = db;
        _publisher = publisher;
        _sensorService = sensorService ?? new SensorService(db);
    }

    [HttpPost]
    public async Task<IActionResult> Register([FromBody] RegisterSensorRequest request, CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var maxThreshold = request.MaxThreshold ?? request.Threshold;
        var (ok, statusCode, error, sensor) = await _sensorService.RegisterAsync(
            request.SensorCode,
            request.Name,
            request.SensorType,
            request.Unit,
            request.Location,
            request.MinThreshold,
            maxThreshold,
            request.DeviceId,
            ct);

        if (!ok || sensor is null)
            return StatusCode(statusCode, new { message = error });

        return CreatedAtAction(nameof(GetById), new { id = sensor.Id }, MapSensor(sensor));
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] string? sensorType = null, [FromQuery] bool includeInactive = false, CancellationToken ct = default)
    {
        var sensors = await _sensorService.GetAllAsync(sensorType, includeInactive, ct);
        return Ok(sensors.Select(MapSensor));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id, CancellationToken ct = default)
    {
        var sensor = await _sensorService.FindSensorAsync(id, asNoTracking: true, ct);
        return sensor is null ? NotFound(new { message = "Không tìm thấy cảm biến." }) : Ok(MapSensor(sensor));
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] UpdateSensorRequest request, CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
            return ValidationProblem(ModelState);

        var (ok, statusCode, error, sensor) = await _sensorService.UpdateAsync(
            id, request.Name, request.SensorType, request.Unit, request.Location,
            request.MinThreshold, request.MaxThreshold, request.IsActive, ct);

        if (!ok || sensor is null)
            return StatusCode(statusCode, new { message = error });

        return Ok(MapSensor(sensor));
    }

    [HttpPatch("{id}/threshold")]
    public async Task<IActionResult> UpdateThreshold(string id, [FromBody] UpdateThresholdRequest request, CancellationToken ct = default)
    {
        var (ok, statusCode, error, sensor) = await _sensorService.UpdateThresholdAsync(
            id, request.MinThreshold, request.MaxThreshold, ct);

        if (!ok || sensor is null)
            return StatusCode(statusCode, new { message = error });

        return Ok(MapSensor(sensor));
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct = default)
    {
        var deleted = await _sensorService.DeactivateAsync(id, ct);
        return deleted ? NoContent() : NotFound(new { message = "Không tìm thấy cảm biến." });
    }

    [HttpGet("readings")]
    public async Task<IActionResult> GetAllReadings(
        [FromQuery] string? sensorCode = null,
        [FromQuery] string? sensorType = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        CancellationToken ct = default)
    {
        if (from.HasValue && to.HasValue && from > to)
            return BadRequest(new { message = "Thời gian bắt đầu (from) không được lớn hơn thời gian kết thúc (to)." });

        var (total, items) = await _sensorService.GetAllReadingsAsync(sensorCode, sensorType, from, to, page, pageSize, ct);
        return Ok(new
        {
            total,
            page = Math.Max(1, page),
            pageSize = Math.Clamp(pageSize, 1, 1000),
            items = items.Select(m => MapMeasurement(m.Sensor!, m))
        });
    }

    [HttpGet("analytics")]
    public async Task<IActionResult> GetAnalytics(
        [FromQuery] string? sensorCode = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        CancellationToken ct = default)
    {
        if (from.HasValue && to.HasValue && from > to)
            return BadRequest(new { message = "Thời gian bắt đầu (from) không được lớn hơn thời gian kết thúc (to)." });

        var result = await _sensorService.GetAnalyticsAsync(sensorCode, from, to, ct);
        return Ok(result);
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
            measuredAt,
            Guid.NewGuid().ToString("N"));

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

public class UpdateSensorRequest
{
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [Required, MaxLength(50)] public string SensorType { get; set; } = "";
    [MaxLength(20)] public string? Unit { get; set; }
    [MaxLength(100)] public string? Location { get; set; }
    public decimal? MinThreshold { get; set; }
    public decimal? MaxThreshold { get; set; }
    public bool IsActive { get; set; } = true;
}

public class UpdateThresholdRequest
{
    public decimal? MinThreshold { get; set; }
    public decimal? MaxThreshold { get; set; }
}
