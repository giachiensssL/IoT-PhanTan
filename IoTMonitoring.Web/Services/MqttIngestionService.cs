using System.Text;
using System.Text.Json;
using IoTMonitoring.Shared.Data;
using IoTMonitoring.Web.Hubs;
using IoTMonitoring.Shared.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MQTTnet;

namespace IoTMonitoring.Web.Services;

public class MqttIngestionService : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<SensorHub> _hub;
    private readonly ILogger<MqttIngestionService> _logger;

    public MqttIngestionService(IConfiguration configuration, IServiceScopeFactory scopeFactory,
        IHubContext<SensorHub> hub, ILogger<MqttIngestionService> logger)
    {
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _hub = hub;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var broker = _configuration["Mqtt:Host"] ?? "localhost";
        var port = _configuration.GetValue("Mqtt:Port", 1883);

        while (!stoppingToken.IsCancellationRequested)
        {
            var client = new MqttClientFactory().CreateMqttClient();
            try
            {
                client.ApplicationMessageReceivedAsync += OnMessage;
                var options = new MqttClientOptionsBuilder()
                    .WithTcpServer(broker, port)
                    .WithClientId($"iot-web-{Guid.NewGuid():N}")
                    .WithCleanSession()
                    .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
                    .Build();

                await client.ConnectAsync(options, stoppingToken);
                await client.SubscribeAsync(new MqttTopicFilterBuilder()
                    .WithTopic("iot/devices/+/data").WithAtLeastOnceQoS().Build(), stoppingToken);
                await client.SubscribeAsync(new MqttTopicFilterBuilder()
                    .WithTopic("iot/devices/+/status").WithAtLeastOnceQoS().Build(), stoppingToken);
                _logger.LogInformation("MQTT connected to {Broker}:{Port}", broker, port);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "MQTT connection unavailable; retrying in 5 seconds");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            finally
            {
                if (client.IsConnected)
                    await client.DisconnectAsync(cancellationToken: stoppingToken);
                client.Dispose();
            }
        }
    }

    private async Task OnMessage(MqttApplicationMessageReceivedEventArgs e)
    {
        try
        {
            var topic = e.ApplicationMessage.Topic;
            var payload = Encoding.UTF8.GetString(e.ApplicationMessage.Payload);
            if (topic.EndsWith("/data", StringComparison.Ordinal))
                await ProcessData(payload);
            else if (topic.EndsWith("/status", StringComparison.Ordinal))
                await ProcessStatus(payload);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Rejected invalid MQTT message");
        }
    }

    private async Task ProcessStatus(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var code = root.GetProperty("deviceId").GetString();
        var status = root.TryGetProperty("status", out var statusElement)
            ? statusElement.GetString() ?? "Offline" : "Offline";
        if (string.IsNullOrWhiteSpace(code)) return;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var device = await db.Devices.FirstOrDefaultAsync(x => x.DeviceCode == code);
        if (device is null || !device.IsEnabled) return;
        device.Status = status;
        device.LastSeenAt = status == "Online" ? DateTime.UtcNow : device.LastSeenAt;
        db.DeviceStatusLogs.Add(new DeviceStatusLog
        {
            DeviceId = device.Id, Status = status, RecordedAt = DateTime.UtcNow,
            Message = root.TryGetProperty("message", out var message) ? message.GetString() : null
        });
        await db.SaveChangesAsync();
        await _hub.Clients.Group("Dashboard").SendAsync("DeviceStatusChanged", new
        {
            deviceId = device.DeviceCode, status = device.Status, lastSeenAt = device.LastSeenAt
        });
    }

    private async Task ProcessData(string payload)
    {
        using var doc = JsonDocument.Parse(payload);
        var root = doc.RootElement;
        var code = root.GetProperty("deviceId").GetString();
        var temperature = (decimal)root.GetProperty("temperature").GetDouble();
        var humidity = (decimal)root.GetProperty("humidity").GetDouble();
        if (string.IsNullOrWhiteSpace(code) ||
            temperature is < -50 or > 150 || humidity is < 0 or > 100) return;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var device = await db.Devices.FirstOrDefaultAsync(x => x.DeviceCode == code);
        if (device is null || !device.IsEnabled) return;

        var config = await db.AlertConfigurations
            .FirstOrDefaultAsync(x => x.DeviceId == device.Id && x.IsActive);
        config ??= await db.AlertConfigurations.FirstOrDefaultAsync(x => x.DeviceId == null && x.IsActive);
        config ??= new AlertConfiguration();

        var abnormal = temperature < config.TemperatureMin || temperature > config.TemperatureMax ||
                       humidity < config.HumidityMin || humidity > config.HumidityMax;

        var reading = new SensorReading
        {
            DeviceId = device.Id, Temperature = temperature, Humidity = humidity,
            RecordedAt = DateTime.UtcNow, Status = abnormal ? "Abnormal" : "Normal"
        };
        db.SensorReadings.Add(reading);
        if (device.Status != "Online")
        {
            device.Status = "Online";
            db.DeviceStatusLogs.Add(new DeviceStatusLog
            {
                DeviceId = device.Id, Status = "Online", RecordedAt = DateTime.UtcNow,
                Message = "Data received"
            });
        }
        device.LastSeenAt = DateTime.UtcNow;

        var alerts = new List<Alert>();
        await AddThresholdAlert(db, device, "Temperature", "Nhiệt độ quá cao",
            temperature, config.TemperatureMax, temperature > config.TemperatureMax, "Critical", alerts);
        await AddThresholdAlert(db, device, "Temperature", "Nhiệt độ quá thấp",
            temperature, config.TemperatureMin, temperature < config.TemperatureMin, "Warning", alerts);
        await AddThresholdAlert(db, device, "Humidity", "Độ ẩm quá cao",
            humidity, config.HumidityMax, humidity > config.HumidityMax, "Warning", alerts);
        await AddThresholdAlert(db, device, "Humidity", "Độ ẩm quá thấp",
            humidity, config.HumidityMin, humidity < config.HumidityMin, "Warning", alerts);

        await db.SaveChangesAsync();
        await _hub.Clients.Group("Dashboard").SendAsync("ReceiveSensorData", new
        {
            deviceId = device.DeviceCode, temperature, humidity,
            recordedAt = reading.RecordedAt, status = reading.Status
        });
        await _hub.Clients.Group("Dashboard").SendAsync("DeviceStatusChanged", new
        {
            deviceId = device.DeviceCode, status = "Online", lastSeenAt = device.LastSeenAt
        });
        foreach (var alert in alerts)
        {
            await _hub.Clients.Group("Dashboard").SendAsync("ReceiveAlert", new
            {
                id = alert.Id, deviceId = device.DeviceCode, alert.AlertType,
                alert.Message, alert.ActualValue, alert.Severity, alert.TriggeredAt
            });
        }
    }

    private async Task AddThresholdAlert(AppDbContext db, Device device, string type, string message,
        decimal actual, decimal threshold, bool exceeded, string severity, List<Alert> alerts)
    {
        if (!exceeded) return;
        var recent = await db.Alerts
            .Where(x => x.DeviceId == device.Id && x.AlertType == message && x.Status == "Open")
            .Where(x => x.TriggeredAt >= DateTime.UtcNow.AddMinutes(-5))
            .AnyAsync();
        if (recent) return;
        var alert = new Alert
        {
            DeviceId = device.Id, AlertType = message, Message = $"{message} tại {device.Name}",
            ActualValue = actual, ThresholdValue = threshold, Severity = severity,
            Status = "Open", TriggeredAt = DateTime.UtcNow
        };
        db.Alerts.Add(alert);
        alerts.Add(alert);
    }
}
