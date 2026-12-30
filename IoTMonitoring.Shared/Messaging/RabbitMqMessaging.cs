using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace IoTMonitoring.Shared.Messaging;

public static class RabbitMqConstants
{
    public const string ReadingsQueue = "iot.sensor.readings";
    public const string ReadingsDlq = "iot.sensor.readings.dlq";
    public const string NotificationDlq = "iot.notification.dlq";
    public const string DeadLetterExchange = "iot.sensor.dlx";
    public const string EventsExchange = "iot.sensor.events";
    public const string ReadingProcessedRoutingKey = "reading.processed";
    public const string AlertTriggeredRoutingKey = "alert.triggered";
}

public record SensorReadingQueuedMessage(
    int SensorId,
    string SensorCode,
    decimal Value,
    DateTime MeasuredAt,
    string? MessageId = null);

public record ReadingProcessedEvent(
    long MeasurementId,
    int SensorId,
    string SensorCode,
    string SensorName,
    string SensorType,
    string Unit,
    string Location,
    decimal Value,
    DateTime MeasuredAt,
    decimal? ThresholdMin,
    decimal? ThresholdMax,
    string AlertStatus,
    bool IsAlert,
    string? DeviceCode);

public record ThresholdAlertEvent(
    long AlertId,
    int SensorId,
    string SensorCode,
    string SensorName,
    string SensorType,
    string Unit,
    string Location,
    decimal Value,
    decimal? ThresholdMin,
    decimal? ThresholdMax,
    decimal ThresholdExceeded,
    string AlertStatus,
    string Severity,
    string Message,
    DateTime TriggeredAt,
    string? DeviceCode);

public static class RabbitMqHelper
{
    public static ConnectionFactory CreateConnectionFactory(IConfiguration configuration)
    {
        return new ConnectionFactory
        {
            HostName = configuration["RabbitMQ:Host"] ?? "localhost",
            Port = int.TryParse(configuration["RabbitMQ:Port"], out var port) ? port : 5672,
            UserName = configuration["RabbitMQ:Username"] ?? "guest",
            Password = configuration["RabbitMQ:Password"] ?? "guest",
            VirtualHost = configuration["RabbitMQ:VirtualHost"] ?? "/",
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
        };
    }

    public static void DeclareTopology(IConnection connection, ref IModel channel)
    {
        DeclareTopologyCore(channel);

        var readingsArgs = new Dictionary<string, object>
        {
            ["x-dead-letter-exchange"] = RabbitMqConstants.DeadLetterExchange,
            ["x-dead-letter-routing-key"] = RabbitMqConstants.ReadingsQueue
        };

        DeclareQueueWithDlxFallback(connection, ref channel, RabbitMqConstants.ReadingsQueue, readingsArgs);
    }

    public static void DeclareQueueWithDlxFallback(
        IConnection connection,
        ref IModel channel,
        string queueName,
        IDictionary<string, object> dlxArgs)
    {
        try
        {
            channel.QueueDeclare(
                queue: queueName,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: dlxArgs);
        }
        catch (RabbitMQ.Client.Exceptions.OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 406)
        {
            channel.Dispose();
            channel = connection.CreateModel();
            try
            {
                channel.QueueDelete(queueName, ifUnused: false, ifEmpty: true);
                channel.QueueDeclare(
                    queue: queueName,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: dlxArgs);
            }
            catch
            {
                if (channel.IsClosed)
                {
                    channel.Dispose();
                    channel = connection.CreateModel();
                }
                channel.QueueDeclare(
                    queue: queueName,
                    durable: true,
                    exclusive: false,
                    autoDelete: false,
                    arguments: null);
            }
        }
    }

    public static void DeclareTopology(IModel channel)
    {
        DeclareTopologyCore(channel);

        var readingsArgs = new Dictionary<string, object>
        {
            ["x-dead-letter-exchange"] = RabbitMqConstants.DeadLetterExchange,
            ["x-dead-letter-routing-key"] = RabbitMqConstants.ReadingsQueue
        };

        channel.QueueDeclare(
            queue: RabbitMqConstants.ReadingsQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: readingsArgs);
    }

    private static void DeclareTopologyCore(IModel channel)
    {
        channel.ExchangeDeclare(
            exchange: RabbitMqConstants.DeadLetterExchange,
            type: ExchangeType.Direct,
            durable: true,
            autoDelete: false,
            arguments: null);

        channel.QueueDeclare(
            queue: RabbitMqConstants.ReadingsDlq,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null);
        channel.QueueBind(
            queue: RabbitMqConstants.ReadingsDlq,
            exchange: RabbitMqConstants.DeadLetterExchange,
            routingKey: RabbitMqConstants.ReadingsQueue);

        channel.QueueDeclare(
            queue: RabbitMqConstants.NotificationDlq,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null);
        channel.QueueBind(
            queue: RabbitMqConstants.NotificationDlq,
            exchange: RabbitMqConstants.DeadLetterExchange,
            routingKey: "iot.notification.service");

        channel.ExchangeDeclare(
            exchange: RabbitMqConstants.EventsExchange,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null);
    }
}
