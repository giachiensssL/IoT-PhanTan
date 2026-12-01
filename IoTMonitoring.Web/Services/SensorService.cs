using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Models;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Services;

public interface ISensorService
{
    Task<Sensor?> FindSensorAsync(string id, bool asNoTracking = true, CancellationToken ct = default);
    Task<IReadOnlyList<Sensor>> GetAllAsync(string? sensorType = null, bool includeInactive = false, CancellationToken ct = default);
    Task<(bool ok, int statusCode, string? error, Sensor? sensor)> RegisterAsync(
        string? sensorCode, string name, string sensorType, string? unit, string? location,
        decimal? minThreshold, decimal? maxThreshold, int? deviceId, CancellationToken ct = default);
    Task<(bool ok, int statusCode, string? error, Sensor? sensor)> UpdateThresholdAsync(
        string id, decimal? minThreshold, decimal? maxThreshold, CancellationToken ct = default);
    Task<(bool ok, int statusCode, string? error, Sensor? sensor)> UpdateAsync(
        string id, string name, string sensorType, string? unit, string? location,
        decimal? minThreshold, decimal? maxThreshold, bool isActive, CancellationToken ct = default);
    Task<bool> DeactivateAsync(string id, CancellationToken ct = default);
    Task<(int total, List<SensorMeasurement> items)> GetAllReadingsAsync(
        string? sensorCode, string? sensorType, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default);
    Task<object> GetAnalyticsAsync(string? sensorCode, DateTime? from, DateTime? to, CancellationToken ct = default);
}

public sealed class SensorService : ISensorService
{
    private readonly AppDbContext _db;

    public SensorService(AppDbContext db) => _db = db;

    public async Task<Sensor?> FindSensorAsync(string id, bool asNoTracking = true, CancellationToken ct = default)
    {
        var query = asNoTracking ? _db.Sensors.AsNoTracking() : _db.Sensors.AsQueryable();
        if (int.TryParse(id, out var numericId))
        {
            var byId = await query.FirstOrDefaultAsync(x => x.Id == numericId, ct);
            if (byId is not null)
                return byId;
        }

        return await query.FirstOrDefaultAsync(x => x.SensorCode == id, ct);
    }

    public async Task<IReadOnlyList<Sensor>> GetAllAsync(string? sensorType = null, bool includeInactive = false, CancellationToken ct = default)
    {
        var query = _db.Sensors.AsNoTracking().AsQueryable();
        if (!includeInactive)
            query = query.Where(x => x.IsActive);
        if (!string.IsNullOrWhiteSpace(sensorType))
            query = query.Where(x => x.SensorType == sensorType);

        return await query.OrderBy(x => x.Id).ToListAsync(ct);
    }

    public async Task<(bool ok, int statusCode, string? error, Sensor? sensor)> RegisterAsync(
        string? sensorCode, string name, string sensorType, string? unit, string? location,
        decimal? minThreshold, decimal? maxThreshold, int? deviceId, CancellationToken ct = default)
    {
        var code = string.IsNullOrWhiteSpace(sensorCode)
            ? $"SENSOR_{Guid.NewGuid():N}"[..15].ToUpperInvariant()
            : sensorCode.Trim();

        if (await _db.Sensors.AnyAsync(x => x.SensorCode == code, ct))
            return (false, StatusCodes.Status409Conflict, $"Cảm biến với mã '{code}' đã tồn tại.", null);

        if (minThreshold.HasValue && maxThreshold.HasValue && minThreshold > maxThreshold)
            return (false, StatusCodes.Status400BadRequest, "Ngưỡng tối thiểu không được lớn hơn ngưỡng tối đa.", null);

        var sensor = new Sensor
        {
            SensorCode = code,
            Name = name.Trim(),
            SensorType = sensorType.Trim(),
            Unit = unit?.Trim() ?? "",
            Location = location?.Trim() ?? "",
            MinThreshold = minThreshold,
            MaxThreshold = maxThreshold,
            DeviceId = deviceId,
            IsActive = true,
            Status = "Offline",
            AlertStatus = "Normal",
            CreatedAt = DateTime.UtcNow
        };

        _db.Sensors.Add(sensor);
        await _db.SaveChangesAsync(ct);
        return (true, StatusCodes.Status201Created, null, sensor);
    }

    public async Task<(bool ok, int statusCode, string? error, Sensor? sensor)> UpdateThresholdAsync(
        string id, decimal? minThreshold, decimal? maxThreshold, CancellationToken ct = default)
    {
        if (minThreshold.HasValue && maxThreshold.HasValue && minThreshold > maxThreshold)
            return (false, StatusCodes.Status400BadRequest, "Ngưỡng tối thiểu không được lớn hơn ngưỡng tối đa.", null);

        var sensor = await FindSensorAsync(id, asNoTracking: false, ct);
        if (sensor is null)
            return (false, StatusCodes.Status404NotFound, "Không tìm thấy cảm biến.", null);

        sensor.MinThreshold = minThreshold;
        sensor.MaxThreshold = maxThreshold;
        await _db.SaveChangesAsync(ct);
        return (true, StatusCodes.Status200OK, null, sensor);
    }

    public async Task<(bool ok, int statusCode, string? error, Sensor? sensor)> UpdateAsync(
        string id, string name, string sensorType, string? unit, string? location,
        decimal? minThreshold, decimal? maxThreshold, bool isActive, CancellationToken ct = default)
    {
        if (minThreshold.HasValue && maxThreshold.HasValue && minThreshold > maxThreshold)
            return (false, StatusCodes.Status400BadRequest, "Ngưỡng tối thiểu không được lớn hơn ngưỡng tối đa.", null);

        var sensor = await FindSensorAsync(id, asNoTracking: false, ct);
        if (sensor is null)
            return (false, StatusCodes.Status404NotFound, "Không tìm thấy cảm biến.", null);

        sensor.Name = name.Trim();
        sensor.SensorType = sensorType.Trim();
        sensor.Unit = unit?.Trim() ?? "";
        sensor.Location = location?.Trim() ?? "";
        sensor.MinThreshold = minThreshold;
        sensor.MaxThreshold = maxThreshold;
        sensor.IsActive = isActive;
        if (!isActive)
            sensor.Status = "Offline";

        await _db.SaveChangesAsync(ct);
        return (true, StatusCodes.Status200OK, null, sensor);
    }

    public async Task<bool> DeactivateAsync(string id, CancellationToken ct = default)
    {
        var sensor = await FindSensorAsync(id, asNoTracking: false, ct);
        if (sensor is null)
            return false;

        sensor.IsActive = false;
        sensor.Status = "Offline";
        await _db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<(int total, List<SensorMeasurement> items)> GetAllReadingsAsync(
        string? sensorCode, string? sensorType, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 1000);

        var query = _db.SensorMeasurements.AsNoTracking()
            .Include(x => x.Sensor)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(sensorCode))
            query = query.Where(x => x.Sensor != null && x.Sensor.SensorCode == sensorCode);
        if (!string.IsNullOrWhiteSpace(sensorType))
            query = query.Where(x => x.Sensor != null && x.Sensor.SensorType == sensorType);
        if (from.HasValue)
            query = query.Where(x => x.MeasuredAt >= from.Value);
        if (to.HasValue)
            query = query.Where(x => x.MeasuredAt <= to.Value);

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.MeasuredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (total, items);
    }

    public async Task<object> GetAnalyticsAsync(string? sensorCode, DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var query = _db.SensorMeasurements.AsNoTracking()
            .Include(x => x.Sensor)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(sensorCode))
            query = query.Where(x => x.Sensor != null && x.Sensor.SensorCode == sensorCode);
        if (from.HasValue)
            query = query.Where(x => x.MeasuredAt >= from.Value);
        if (to.HasValue)
            query = query.Where(x => x.MeasuredAt <= to.Value);

        var rows = await query
            .GroupBy(x => new
            {
                x.SensorId,
                SensorCode = x.Sensor!.SensorCode,
                SensorName = x.Sensor.Name,
                SensorType = x.Sensor.SensorType,
                Unit = x.Sensor.Unit
            })
            .Select(g => new
            {
                sensorId = g.Key.SensorId,
                sensorCode = g.Key.SensorCode,
                sensorName = g.Key.SensorName,
                sensorType = g.Key.SensorType,
                unit = g.Key.Unit,
                count = g.Count(),
                alertCount = g.Count(x => x.IsAlert),
                average = Math.Round(g.Average(x => x.Value), 2),
                min = g.Min(x => x.Value),
                max = g.Max(x => x.Value),
                latestAt = g.Max(x => x.MeasuredAt)
            })
            .OrderBy(x => x.sensorCode)
            .ToListAsync(ct);

        var totalReadings = rows.Sum(x => x.count);
        var totalAlerts = rows.Sum(x => x.alertCount);

        return new
        {
            totalReadings,
            totalAlerts,
            sensors = rows
        };
    }
}
