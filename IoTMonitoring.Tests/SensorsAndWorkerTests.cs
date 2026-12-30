using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Messaging;
using IoTMonitoring.Shared.Models;
using IoTMonitoring.Web.Controllers.Api;
using IoTMonitoring.Web.Services;
using IoTMonitoring.Worker;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace IoTMonitoring.Tests;

public class SensorsAndWorkerTests
{
    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        return new AppDbContext(options);
    }

    private sealed class FakePublisher : IRabbitMqReadingPublisher
    {
        public List<SensorReadingQueuedMessage> Published { get; } = new();
        public void PublishReading(SensorReadingQueuedMessage message) => Published.Add(message);
    }

    [Fact]
    public async Task RegisterAndListSensors_Works()
    {
        await using var db = CreateDb();
        var controller = new SensorsController(db, new FakePublisher());

        var created = await controller.Register(new RegisterSensorRequest
        {
            SensorCode = "TEMP_01",
            Name = "Cảm biến nhiệt độ 01",
            SensorType = "Temperature",
            Unit = "°C",
            Location = "Phòng server",
            MinThreshold = 18m,
            MaxThreshold = 35m
        });

        Assert.IsType<CreatedAtActionResult>(created);

        var listResult = await controller.GetAll();
        var ok = Assert.IsType<OkObjectResult>(listResult);
        var items = Assert.IsAssignableFrom<IEnumerable<object>>(ok.Value);
        Assert.Single(items);
    }

    [Fact]
    public async Task IngestReading_PublishesToQueue_AndReturnsAccepted()
    {
        await using var db = CreateDb();
        var sensor = new Sensor
        {
            SensorCode = "HUM_01",
            Name = "Cảm biến độ ẩm 01",
            SensorType = "Humidity",
            Unit = "%",
            MinThreshold = 30m,
            MaxThreshold = 70m
        };
        db.Sensors.Add(sensor);
        await db.SaveChangesAsync();

        var publisher = new FakePublisher();
        var controller = new SensorsController(db, publisher);

        var result = await controller.IngestReading("HUM_01", new CreateReadingRequest
        {
            Value = 65.5m,
            MeasuredAt = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc)
        });

        Assert.IsType<AcceptedResult>(result);
        Assert.Single(publisher.Published);
        Assert.Equal(sensor.Id, publisher.Published[0].SensorId);
        Assert.Equal(65.5m, publisher.Published[0].Value);
    }

    [Fact]
    public async Task GetLatestAndHistoryReadings_FilterByTimeRange()
    {
        await using var db = CreateDb();
        var sensor = new Sensor
        {
            SensorCode = "CO2_01",
            Name = "Cảm biến CO2",
            SensorType = "CO2",
            Unit = "ppm",
            MinThreshold = 300m,
            MaxThreshold = 1000m
        };
        db.Sensors.Add(sensor);
        await db.SaveChangesAsync();

        var t1 = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc);
        var t3 = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

        db.SensorMeasurements.AddRange(
            new SensorMeasurement { SensorId = sensor.Id, Value = 500m, MeasuredAt = t1, ThresholdMin = 300m, ThresholdMax = 1000m, AlertStatus = "Normal", IsAlert = false },
            new SensorMeasurement { SensorId = sensor.Id, Value = 800m, MeasuredAt = t2, ThresholdMin = 300m, ThresholdMax = 1000m, AlertStatus = "Normal", IsAlert = false },
            new SensorMeasurement { SensorId = sensor.Id, Value = 1200m, MeasuredAt = t3, ThresholdMin = 300m, ThresholdMax = 1000m, AlertStatus = "Critical", IsAlert = true }
        );
        await db.SaveChangesAsync();

        var controller = new SensorsController(db, new FakePublisher());

        var latest = await controller.GetLatestReading(sensor.Id.ToString());
        Assert.IsType<OkObjectResult>(latest);

        var history = await controller.GetReadingsHistory(sensor.SensorCode, t1.AddMinutes(30), t2.AddMinutes(30));
        var okHistory = Assert.IsType<OkObjectResult>(history);
        var totalProp = okHistory.Value!.GetType().GetProperty("total")!.GetValue(okHistory.Value);
        Assert.Equal(1, totalProp);
    }

    private sealed class FailingPublisher : IRabbitMqReadingPublisher
    {
        public void PublishReading(SensorReadingQueuedMessage message)
            => throw new InvalidOperationException("RabbitMQ connection refused");
    }

    [Fact]
    public async Task RegisterDuplicateSensor_ReturnsConflict()
    {
        await using var db = CreateDb();
        var controller = new SensorsController(db, new FakePublisher());
        var req = new RegisterSensorRequest { SensorCode = "DUP_01", Name = "Temp", SensorType = "Temperature" };
        await controller.Register(req);

        var dup = await controller.Register(req);
        var obj = Assert.IsType<ObjectResult>(dup);
        Assert.Equal(409, obj.StatusCode);
    }

    [Fact]
    public async Task RegisterInvalidThreshold_ReturnsBadRequest()
    {
        await using var db = CreateDb();
        var controller = new SensorsController(db, new FakePublisher());
        var res = await controller.Register(new RegisterSensorRequest
        {
            SensorCode = "BAD_TH",
            Name = "Invalid",
            SensorType = "Temperature",
            MinThreshold = 40m,
            MaxThreshold = 10m
        });
        var obj = Assert.IsType<ObjectResult>(res);
        Assert.Equal(400, obj.StatusCode);
    }

    [Fact]
    public async Task IngestReading_UnknownSensor_ReturnsNotFound()
    {
        await using var db = CreateDb();
        var controller = new SensorsController(db, new FakePublisher());
        var res = await controller.IngestReading("NO_SUCH_SENSOR", new CreateReadingRequest { Value = 25m });
        Assert.IsType<NotFoundObjectResult>(res);
    }

    [Fact]
    public async Task IngestReading_WhenRabbitMqUnavailable_Returns503()
    {
        await using var db = CreateDb();
        db.Sensors.Add(new Sensor { SensorCode = "TEMP_FAIL", Name = "Temp", SensorType = "Temperature" });
        await db.SaveChangesAsync();

        var controller = new SensorsController(db, new FailingPublisher());
        var res = await controller.IngestReading("TEMP_FAIL", new CreateReadingRequest { Value = 25m });
        var obj = Assert.IsType<ObjectResult>(res);
        Assert.Equal(503, obj.StatusCode);
    }

    [Fact]
    public async Task UpdateThreshold_ValidAndInvalid_Works()
    {
        await using var db = CreateDb();
        db.Sensors.Add(new Sensor { SensorCode = "TH_01", Name = "Temp", SensorType = "Temperature", MinThreshold = 10m, MaxThreshold = 30m });
        await db.SaveChangesAsync();

        var controller = new SensorsController(db, new FakePublisher());
        var ok = await controller.UpdateThreshold("TH_01", new UpdateThresholdRequest { MinThreshold = 15m, MaxThreshold = 32m });
        Assert.IsType<OkObjectResult>(ok);

        var bad = await controller.UpdateThreshold("TH_01", new UpdateThresholdRequest { MinThreshold = 35m, MaxThreshold = 20m });
        var obj = Assert.IsType<ObjectResult>(bad);
        Assert.Equal(400, obj.StatusCode);
    }

    [Fact]
    public async Task GetAllReadings_InvalidDateRange_ReturnsBadRequest()
    {
        await using var db = CreateDb();
        var controller = new SensorsController(db, new FakePublisher());
        var res = await controller.GetAllReadings(from: DateTime.UtcNow, to: DateTime.UtcNow.AddHours(-1));
        Assert.IsType<BadRequestObjectResult>(res);
    }

    [Fact]
    public async Task GetAnalytics_ComputesAggregationsFromMeasurements()
    {
        await using var db = CreateDb();
        var sensor = new Sensor { SensorCode = "AN_01", Name = "Temp", SensorType = "Temperature", Unit = "°C" };
        db.Sensors.Add(sensor);
        await db.SaveChangesAsync();

        db.SensorMeasurements.AddRange(
            new SensorMeasurement { SensorId = sensor.Id, Value = 20m, MeasuredAt = DateTime.UtcNow.AddMinutes(-2), IsAlert = false },
            new SensorMeasurement { SensorId = sensor.Id, Value = 40m, MeasuredAt = DateTime.UtcNow.AddMinutes(-1), IsAlert = true }
        );
        await db.SaveChangesAsync();

        var controller = new SensorsController(db, new FakePublisher());
        var res = await controller.GetAnalytics();
        var ok = Assert.IsType<OkObjectResult>(res);
        var total = ok.Value!.GetType().GetProperty("totalReadings")!.GetValue(ok.Value);
        Assert.Equal(2, total);
    }

    [Fact]
    public async Task MonitorWorker_ProcessMessage_IdempotencyAndAlertLifecycle()
    {
        var dbName = Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        await using var provider = services.BuildServiceProvider();

        int sensorId;
        using (var seedScope = provider.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var s = new Sensor { SensorCode = "W_01", Name = "Server Temp", SensorType = "Temperature", Unit = "°C", MinThreshold = 18m, MaxThreshold = 35m };
            db.Sensors.Add(s);
            await db.SaveChangesAsync();
            sensorId = s.Id;
        }

        var cfg = new ConfigurationBuilder().Build();
        var worker = new MonitorWorker(cfg, provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<MonitorWorker>.Instance);

        // 1. First over-threshold reading creates 1 Open alert
        await worker.ProcessMessageAsync(new SensorReadingQueuedMessage(sensorId, "W_01", 39m, DateTime.UtcNow, "msg-1"), null, CancellationToken.None);
        // 2. Duplicate MessageId is skipped
        await worker.ProcessMessageAsync(new SensorReadingQueuedMessage(sensorId, "W_01", 39m, DateTime.UtcNow, "msg-1"), null, CancellationToken.None);
        // 3. Second over-threshold reading does NOT create duplicate Open alert
        await worker.ProcessMessageAsync(new SensorReadingQueuedMessage(sensorId, "W_01", 40m, DateTime.UtcNow, "msg-2"), null, CancellationToken.None);
        // 4. Normal reading auto-resolves the Open alert
        await worker.ProcessMessageAsync(new SensorReadingQueuedMessage(sensorId, "W_01", 25m, DateTime.UtcNow, "msg-3"), null, CancellationToken.None);

        using var verifyScope = provider.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(3, await verifyDb.SensorMeasurements.CountAsync());
        var alerts = await verifyDb.Alerts.ToListAsync();
        Assert.Single(alerts);
        Assert.Equal("Resolved", alerts[0].Status);
    }

    [Theory]
    [InlineData(25.0, false, "Normal")]
    [InlineData(35.0, false, "Normal")]
    [InlineData(18.0, false, "Normal")]
    [InlineData(38.5, true, "Critical")]
    [InlineData(15.0, true, "Warning")]
    public void MonitorWorker_EvaluateThreshold_DetectsExceededValues(decimal value, bool expectedAlert, string expectedStatus)
    {
        var sensor = new Sensor
        {
            Name = "Nhiệt độ Phòng máy chủ",
            SensorType = "Temperature",
            Unit = "°C",
            MinThreshold = 18m,
            MaxThreshold = 35m
        };

        var (isAlert, alertStatus, _, _, _) = MonitorWorker.EvaluateThreshold(sensor, value);

        Assert.Equal(expectedAlert, isAlert);
        Assert.Equal(expectedStatus, alertStatus);
    }
}
