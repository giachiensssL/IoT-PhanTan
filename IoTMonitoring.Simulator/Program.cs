using MQTTnet;
using MQTTnet.Protocol;

Console.WriteLine("IoT Monitoring Simulator");

var broker = args.Length > 0 ? args[0] : "localhost";
var devices = new[]
{
    new DeviceConfiguration("DEVICE_001", "Phòng khách", 26.0, 58.0),
    new DeviceConfiguration("DEVICE_002", "Phòng làm việc", 24.5, 52.0),
    new DeviceConfiguration("DEVICE_003", "Phòng máy chủ", 31.0, 42.0)
};

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

var factory = new MqttClientFactory();
var client = factory.CreateMqttClient();
var options = new MqttClientOptionsBuilder()
    .WithTcpServer(broker, 1883)
    .WithClientId($"iot-simulator-{Guid.NewGuid():N}")
    .WithCleanSession()
    .Build();

while (!cts.IsCancellationRequested)
{
    try
    {
        await client.ConnectAsync(options, cts.Token);
        Console.WriteLine($"Connected to MQTT broker {broker}:1883");
        break;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"MQTT unavailable: {ex.Message}. Retrying in 5 seconds...");
        await Task.Delay(5000, cts.Token);
    }
}

var random = new Random();
while (!cts.IsCancellationRequested)
{
    if (!client.IsConnected)
    {
        try
        {
            await client.ConnectAsync(options, cts.Token);
            Console.WriteLine("Reconnected to MQTT broker");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Reconnect failed: {ex.Message}");
            await Task.Delay(5000, cts.Token);
            continue;
        }
    }

    foreach (var device in devices)
    {
        var temperature = Math.Round(device.Temperature + (random.NextDouble() - 0.5) * 4.0, 1);
        var humidity = Math.Round(device.Humidity + (random.NextDouble() - 0.5) * 10.0, 1);

        if (random.Next(1, 100) == 1)
            temperature += device.DeviceId == "DEVICE_003" ? 8 : -8;

        var data = new
        {
            deviceId = device.DeviceId,
            temperature,
            humidity,
            timestamp = DateTime.UtcNow
        };
        var status = new
        {
            deviceId = device.DeviceId,
            status = "Online",
            timestamp = DateTime.UtcNow
        };

        var dataMessage = new MqttApplicationMessageBuilder()
            .WithTopic($"iot/devices/{device.DeviceId}/data")
            .WithPayload(System.Text.Json.JsonSerializer.Serialize(data))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();
        var statusMessage = new MqttApplicationMessageBuilder()
            .WithTopic($"iot/devices/{device.DeviceId}/status")
            .WithPayload(System.Text.Json.JsonSerializer.Serialize(status))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();

        try
        {
            await client.PublishAsync(statusMessage, cts.Token);
            await client.PublishAsync(dataMessage, cts.Token);
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} {device.DeviceId} {device.Location}: {temperature} °C | {humidity} %");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Publish failed for {device.DeviceId}: {ex.Message}");
        }
    }

    await Task.Delay(5000, cts.Token);
}

try
{
    await client.DisconnectAsync(cancellationToken: cts.Token);
}
catch { }

public record DeviceConfiguration(string DeviceId, string Location, double Temperature, double Humidity);
