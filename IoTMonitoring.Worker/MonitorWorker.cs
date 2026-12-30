using System.Text;
using System.Text.Json;
using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Messaging;
using IoTMonitoring.Shared.Models;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IoTMonitoring.Worker;

public class MonitorWorker : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MonitorWorker> _logger;

    public MonitorWorker(
        IConfiguration configuration,
        IServiceScopeFactory scopeFactory,
        ILogger<MonitorWorker> logger)
    {
        _configuration = configuration;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            IConnection? connection = null;
            IModel? channel = null;
            try
            {
                var factory = RabbitMqHelper.CreateConnectionFactory(_configuration);
                factory.DispatchConsumersAsync = true;
                connection = factory.CreateConnection();
                channel = connection.CreateModel();

                RabbitMqHelper.DeclareTopology(connection, ref channel);
                channel.BasicQos(prefetchSize: 0, prefetchCount: 10, global: false);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.Received += async (_, ea) =>
                {
                    try
                    {
                        var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                        var msg = JsonSerializer.Deserialize<SensorReadingQueuedMessage>(json);
                        if (msg is null || msg.SensorId <= 0 || string.IsNullOrWhiteSpace(msg.SensorCode))
                        {
                            _logger.LogWarning("Invalid sensor reading message routed to DLQ");
                            channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
                            return;
                        }

                        await ProcessMessageAsync(msg, channel, stoppingToken);
                        channel.BasicAck(ea.DeliveryTag, multiple: false);
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "Malformed JSON message routed to DLQ");
                        channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error processing sensor reading message; routing to DLQ");
                        channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
                    }
                };

                channel.BasicConsume(
                    queue: RabbitMqConstants.ReadingsQueue,
                    autoAck: false,
                    consumer: consumer);

                _logger.LogInformation("Monitor Worker listening on RabbitMQ queue {Queue}", RabbitMqConstants.ReadingsQueue);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Monitor Worker RabbitMQ unavailable; retrying in 5 seconds");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            finally
            {
                channel?.Dispose();
                connection?.Dispose();
            }
        }
    }

    public async Task ProcessMessageAsync(
        SensorReadingQueuedMessage msg,
        IModel? channel,
        CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (!string.IsNullOrWhiteSpace(msg.MessageId) &&
            await db.SensorMeasurements.AnyAsync(x => x.MessageId == msg.MessageId, stoppingToken))
        {
            _logger.LogInformation("Duplicate message {MessageId} for {SensorCode}; skipping", msg.MessageId, msg.SensorCode);
            return;
        }

        var sensor = await db.Sensors
            .Include(x => x.Device)
            .FirstOrDefaultAsync(x => x.Id == msg.SensorId, stoppingToken);

        if (sensor is null || !sensor.IsActive)
        {
            _logger.LogWarning("Sensor {SensorId} ({SensorCode}) not found or inactive; skipping", msg.SensorId, msg.SensorCode);
            return;
        }

        var (isAlert, alertStatus, severity, thresholdExceeded, alertMessage) = EvaluateThreshold(sensor, msg.Value);

        var measurement = new SensorMeasurement
        {
            SensorId = sensor.Id,
            MessageId = msg.MessageId,
            Value = msg.Value,
            MeasuredAt = msg.MeasuredAt,
            ThresholdMin = sensor.MinThreshold,
            ThresholdMax = sensor.MaxThreshold,
            AlertStatus = alertStatus,
            IsAlert = isAlert,
            AlertMessage = alertMessage
        };

        db.SensorMeasurements.Add(measurement);

        sensor.Status = "Online";
        sensor.AlertStatus = alertStatus;
        sensor.LastValue = msg.Value;
        sensor.LastMeasuredAt = msg.MeasuredAt;

        if (sensor.Device is not null)
        {
            sensor.Device.Status = "Online";
            sensor.Device.LastSeenAt = DateTime.UtcNow;
        }

        Alert? createdAlert = null;
        var activeAlerts = await db.Alerts
            .Where(x => x.SensorId == sensor.Id && x.Status != "Resolved")
            .OrderByDescending(x => x.TriggeredAt)
            .ToListAsync(stoppingToken);

        if (isAlert && alertMessage is not null)
        {
            var existing = activeAlerts.FirstOrDefault();
            if (existing is null)
            {
                createdAlert = new Alert
                {
                    DeviceId = sensor.DeviceId,
                    SensorId = sensor.Id,
                    AlertType = sensor.SensorType,
                    Message = alertMessage,
                    ActualValue = msg.Value,
                    ThresholdValue = thresholdExceeded,
                    Severity = severity,
                    Status = "Open",
                    TriggeredAt = DateTime.UtcNow
                };
                db.Alerts.Add(createdAlert);
            }
            else if (existing.Severity != severity && severity == "Critical")
            {
                existing.Severity = severity;
                existing.ActualValue = msg.Value;
                existing.ThresholdValue = thresholdExceeded;
                existing.Message = alertMessage;
                createdAlert = existing;
            }
        }
        else if (activeAlerts.Count > 0)
        {
            foreach (var openAlert in activeAlerts)
            {
                openAlert.Status = "Resolved";
                openAlert.ResolvedAt = DateTime.UtcNow;
                openAlert.ResolutionNote = "Tự động giải quyết: giá trị cảm biến đã trở về ngưỡng bình thường.";
            }
        }

        await db.SaveChangesAsync(stoppingToken);

        if (channel is not null)
        {
            var readingEvent = new ReadingProcessedEvent(
                measurement.Id,
                sensor.Id,
                sensor.SensorCode,
                sensor.Name,
                sensor.SensorType,
                sensor.Unit,
                sensor.Location,
                measurement.Value,
                measurement.MeasuredAt,
                sensor.MinThreshold,
                sensor.MaxThreshold,
                alertStatus,
                isAlert,
                sensor.Device?.DeviceCode);

            PublishEvent(channel, RabbitMqConstants.ReadingProcessedRoutingKey, readingEvent);

            if (createdAlert is not null)
            {
                var alertEvent = new ThresholdAlertEvent(
                    createdAlert.Id,
                    sensor.Id,
                    sensor.SensorCode,
                    sensor.Name,
                    sensor.SensorType,
                    sensor.Unit,
                    sensor.Location,
                    measurement.Value,
                    sensor.MinThreshold,
                    sensor.MaxThreshold,
                    thresholdExceeded,
                    alertStatus,
                    severity,
                    createdAlert.Message,
                    createdAlert.TriggeredAt,
                    sensor.Device?.DeviceCode);

                PublishEvent(channel, RabbitMqConstants.AlertTriggeredRoutingKey, alertEvent);
                _logger.LogWarning("ALERT [{Severity}] {Message}", severity, createdAlert.Message);
            }
        }
        else
        {
            _logger.LogInformation("Processed {SensorCode}: {Value}{Unit} ({Status})",
                sensor.SensorCode, measurement.Value, sensor.Unit, alertStatus);
        }
    }

    public static (bool isAlert, string alertStatus, string severity, decimal thresholdExceeded, string? alertMessage)
        EvaluateThreshold(Sensor sensor, decimal value)
    {
        if (sensor.MaxThreshold.HasValue && value > sensor.MaxThreshold.Value)
        {
            var msg = $"{sensor.Name} vượt ngưỡng tối đa ({value}{sensor.Unit} > {sensor.MaxThreshold.Value}{sensor.Unit})";
            return (true, "Critical", "Critical", sensor.MaxThreshold.Value, msg);
        }

        if (sensor.MinThreshold.HasValue && value < sensor.MinThreshold.Value)
        {
            var msg = $"{sensor.Name} thấp hơn ngưỡng tối thiểu ({value}{sensor.Unit} < {sensor.MinThreshold.Value}{sensor.Unit})";
            return (true, "Warning", "Warning", sensor.MinThreshold.Value, msg);
        }

        return (false, "Normal", "Normal", 0m, null);
    }

    private static void PublishEvent<T>(IModel channel, string routingKey, T payload)
    {
        var json = JsonSerializer.Serialize(payload);
        var body = Encoding.UTF8.GetBytes(json);
        var props = channel.CreateBasicProperties();
        props.Persistent = true;
        props.ContentType = "application/json";

        channel.BasicPublish(
            exchange: RabbitMqConstants.EventsExchange,
            routingKey: routingKey,
            basicProperties: props,
            body: body);
    }
}
