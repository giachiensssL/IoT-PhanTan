using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Messaging;
using IoTMonitoring.Shared.Models;
using IoTMonitoring.Web.Controllers.Api;
using IoTMonitoring.Web.Services;
using IoTMonitoring.Worker;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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

    [Theory]
    [InlineData(25.0, false, "Normal")]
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
