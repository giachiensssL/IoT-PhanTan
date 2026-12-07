using System.Text;
using System.Text.Json;
using IoTMonitoring.Shared.Messaging;
using IoTMonitoring.Web.Hubs;
using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace IoTMonitoring.Web.Services;

public class RabbitMqNotificationService : BackgroundService
{
    private const string NotificationQueue = "iot.notification.service";
    private readonly IConfiguration _configuration;
    private readonly IHubContext<SensorHub> _hub;
    private readonly ILogger<RabbitMqNotificationService> _logger;

    public RabbitMqNotificationService(
        IConfiguration configuration,
        IHubContext<SensorHub> hub,
        ILogger<RabbitMqNotificationService> logger)
    {
        _configuration = configuration;
        _hub = hub;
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

                RabbitMqHelper.DeclareTopology(channel);
                var notifArgs = new Dictionary<string, object>
                {
                    ["x-dead-letter-exchange"] = RabbitMqConstants.DeadLetterExchange,
                    ["x-dead-letter-routing-key"] = NotificationQueue
                };
                channel.QueueDeclare(
                    queue: NotificationQueue,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: notifArgs);
                channel.QueueBind(NotificationQueue, RabbitMqConstants.EventsExchange, RabbitMqConstants.ReadingProcessedRoutingKey);
                channel.QueueBind(NotificationQueue, RabbitMqConstants.EventsExchange, RabbitMqConstants.AlertTriggeredRoutingKey);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.Received += async (_, ea) =>
                {
                    try
                    {
                        var payload = Encoding.UTF8.GetString(ea.Body.ToArray());
                        if (ea.RoutingKey == RabbitMqConstants.ReadingProcessedRoutingKey)
                        {
                            var evt = JsonSerializer.Deserialize<ReadingProcessedEvent>(payload);
                            if (evt is not null)
                            {
                                await _hub.Clients.Group("Dashboard").SendAsync("ReceiveMeasurement", new
                                {
                                    sensorId = evt.SensorId,
                                    sensorCode = evt.SensorCode,
                                    sensorName = evt.SensorName,
                                    sensorType = evt.SensorType,
                                    unit = evt.Unit,
                                    location = evt.Location,
                                    value = evt.Value,
                                    measuredAt = evt.MeasuredAt,
                                    minThreshold = evt.ThresholdMin,
                                    maxThreshold = evt.ThresholdMax,
                                    alertStatus = evt.AlertStatus,
                                    isAlert = evt.IsAlert,
                                    deviceCode = evt.DeviceCode
                                }, stoppingToken);
                            }
                        }
                        else if (ea.RoutingKey == RabbitMqConstants.AlertTriggeredRoutingKey)
                        {
                            var alert = JsonSerializer.Deserialize<ThresholdAlertEvent>(payload);
                            if (alert is not null)
                            {
                                await _hub.Clients.Group("Dashboard").SendAsync("ReceiveAlert", new
                                {
                                    id = alert.AlertId,
                                    sensorId = alert.SensorId,
                                    sensorCode = alert.SensorCode,
                                    sensorName = alert.SensorName,
                                    deviceId = alert.DeviceCode ?? alert.SensorCode,
                                    alertType = alert.SensorType,
                                    message = alert.Message,
                                    actualValue = alert.Value,
                                    thresholdValue = alert.ThresholdExceeded,
                                    severity = alert.Severity,
                                    alertStatus = alert.AlertStatus,
                                    triggeredAt = alert.TriggeredAt
                                }, stoppingToken);
                            }
                        }

                        channel.BasicAck(ea.DeliveryTag, multiple: false);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to process RabbitMQ notification event");
                        channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
                    }
                };

                channel.BasicConsume(queue: NotificationQueue, autoAck: false, consumer: consumer);
                _logger.LogInformation("Notification Service listening on RabbitMQ exchange {Exchange}", RabbitMqConstants.EventsExchange);

                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RabbitMQ Notification Service unavailable; retrying in 5 seconds");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            finally
            {
                channel?.Dispose();
                connection?.Dispose();
            }
        }
    }
}
