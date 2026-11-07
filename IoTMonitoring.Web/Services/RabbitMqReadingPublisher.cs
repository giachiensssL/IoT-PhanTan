using System.Text;
using System.Text.Json;
using IoTMonitoring.Shared.Messaging;
using RabbitMQ.Client;

namespace IoTMonitoring.Web.Services;

public interface IRabbitMqReadingPublisher
{
    void PublishReading(SensorReadingQueuedMessage message);
}

public sealed class RabbitMqReadingPublisher : IRabbitMqReadingPublisher, IDisposable
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<RabbitMqReadingPublisher> _logger;
    private readonly object _sync = new();
    private IConnection? _connection;
    private IModel? _channel;

    public RabbitMqReadingPublisher(IConfiguration configuration, ILogger<RabbitMqReadingPublisher> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public void PublishReading(SensorReadingQueuedMessage message)
    {
        lock (_sync)
        {
            EnsureChannel();
            var json = JsonSerializer.Serialize(message);
            var body = Encoding.UTF8.GetBytes(json);
            var props = _channel!.CreateBasicProperties();
            props.Persistent = true;
            props.ContentType = "application/json";

            _channel.BasicPublish(
                exchange: "",
                routingKey: RabbitMqConstants.ReadingsQueue,
                basicProperties: props,
                body: body);
        }
    }

    private void EnsureChannel()
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
            return;

        _channel?.Dispose();
        _connection?.Dispose();

        var factory = RabbitMqHelper.CreateConnectionFactory(_configuration);
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        RabbitMqHelper.DeclareTopology(_channel);
        _logger.LogInformation("RabbitMQ publisher connected to {Host}:{Port}", factory.HostName, factory.Port);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _channel?.Dispose();
            _connection?.Dispose();
        }
    }
}
