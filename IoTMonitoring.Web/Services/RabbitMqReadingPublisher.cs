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
            Exception? lastError = null;
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    EnsureChannel();
                    var enriched = string.IsNullOrWhiteSpace(message.MessageId)
                        ? message with { MessageId = Guid.NewGuid().ToString("N") }
                        : message;
                    var json = JsonSerializer.Serialize(enriched);
                    var body = Encoding.UTF8.GetBytes(json);
                    var props = _channel!.CreateBasicProperties();
                    props.Persistent = true;
                    props.ContentType = "application/json";
                    props.MessageId = enriched.MessageId;

                    _channel.BasicPublish(
                        exchange: "",
                        routingKey: RabbitMqConstants.ReadingsQueue,
                        basicProperties: props,
                        body: body);

                    _channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
                    return;
                }
                catch (Exception ex) when (attempt < 2)
                {
                    lastError = ex;
                    _logger.LogWarning(ex, "RabbitMQ publish attempt {Attempt} failed; reconnecting...", attempt);
                    ResetChannel();
                }
            }

            if (lastError is not null)
                throw lastError;
        }
    }

    private void EnsureChannel()
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
            return;

        ResetChannel();

        var factory = RabbitMqHelper.CreateConnectionFactory(_configuration);
        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();
        RabbitMqHelper.DeclareTopology(_connection, ref _channel);
        _channel.ConfirmSelect();
        _logger.LogInformation("RabbitMQ publisher connected to {Host}:{Port} with Publisher Confirms", factory.HostName, factory.Port);
    }

    private void ResetChannel()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        _channel = null;
        _connection = null;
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
