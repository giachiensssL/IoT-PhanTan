using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

Console.WriteLine("IoT Sensor Clients Simulator (HTTP -> Sensor API -> RabbitMQ)");

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .Build();

var apiBaseUrl = args.Length > 0
    ? args[0].TrimEnd('/')
    : (config["SensorApiBaseUrl"] ?? "http://localhost:5044").TrimEnd('/');
var intervalSeconds = int.TryParse(config["PublishIntervalSeconds"], out var s) ? s : 5;
var demoMode = args.Contains("--demo", StringComparer.OrdinalIgnoreCase);

var sensors = new[]
{
    new SimulatedSensor("DEVICE_001_TEMP", "Nhiệt độ Phòng khách", "Temperature", "°C", "Tầng 1", 18m, 35m, 26.0, 4.0),
    new SimulatedSensor("DEVICE_001_HUM",  "Độ ẩm Phòng khách",   "Humidity",    "%",  "Tầng 1", 30m, 70m, 55.0, 10.0),
    new SimulatedSensor("DEVICE_002_TEMP", "Nhiệt độ Phòng làm việc", "Temperature", "°C", "Tầng 2", 18m, 35m, 24.5, 4.0),
    new SimulatedSensor("DEVICE_002_HUM",  "Độ ẩm Phòng làm việc",   "Humidity",    "%",  "Tầng 2", 30m, 70m, 52.0, 10.0),
    new SimulatedSensor("DEVICE_003_TEMP", "Nhiệt độ Phòng máy chủ", "Temperature", "°C", "Tầng 3", 18m, 35m, 31.0, 5.0),
    new SimulatedSensor("DEVICE_003_HUM",  "Độ ẩm Phòng máy chủ",   "Humidity",    "%",  "Tầng 3", 30m, 70m, 44.0, 10.0),
    new SimulatedSensor("CO2_001",         "Cảm biến CO2 Phòng họp", "CO2",         "ppm","Tầng 2", 300m, 1000m, 650.0, 180.0)
};

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

using var http = new HttpClient { BaseAddress = new Uri(apiBaseUrl), Timeout = TimeSpan.FromSeconds(10) };

Console.WriteLine($"Target Sensor API: {apiBaseUrl}");

// Ensure all simulated sensors are registered via POST /sensors
while (!cts.IsCancellationRequested)
{
    try
    {
        var existingResponse = await http.GetAsync("/sensors", cts.Token);
        existingResponse.EnsureSuccessStatusCode();
        var existingJson = await existingResponse.Content.ReadAsStringAsync(cts.Token);
        using var doc = JsonDocument.Parse(existingJson);
        var existingCodes = doc.RootElement.EnumerateArray()
            .Select(x => x.GetProperty("sensorCode").GetString())
            .Where(x => x is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var sensor in sensors)
        {
            if (existingCodes.Contains(sensor.SensorCode))
                continue;

            var registerPayload = new
            {
                sensorCode = sensor.SensorCode,
                name = sensor.Name,
                sensorType = sensor.SensorType,
                unit = sensor.Unit,
                location = sensor.Location,
                minThreshold = sensor.MinThreshold,
                maxThreshold = sensor.MaxThreshold
            };

            var regResp = await http.PostAsJsonAsync("/sensors", registerPayload, cts.Token);
            if (regResp.IsSuccessStatusCode || regResp.StatusCode == HttpStatusCode.Conflict)
                Console.WriteLine($"Registered sensor: {sensor.SensorCode} ({sensor.Name})");
            else
                Console.WriteLine($"Failed to register {sensor.SensorCode}: {regResp.StatusCode}");
        }

        Console.WriteLine("All sensors ready. Starting telemetry loop...");
        break;
    }
    catch (OperationCanceledException)
    {
        return;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Sensor API unavailable ({ex.Message}). Retrying in 5 seconds...");
        await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
    }
}

var random = new Random();
var paused = false;
var forceSpike = false;
var forceNormal = false;
var cycle = 0;

if (!Console.IsInputRedirected)
{
    Console.WriteLine("Controls: [P]ause/Resume | [A]lert spike | [N]ormal | [Q]uit");
    _ = Task.Run(() =>
    {
        while (!cts.IsCancellationRequested)
        {
            if (Console.KeyAvailable)
            {
                var key = Console.ReadKey(intercept: true).Key;
                if (key == ConsoleKey.P)
                {
                    paused = !paused;
                    Console.WriteLine(paused ? "[SIM] Paused." : "[SIM] Resumed.");
                }
                else if (key == ConsoleKey.A)
                {
                    forceSpike = true;
                    forceNormal = false;
                    Console.WriteLine("[SIM] Next cycle will trigger threshold-exceeding spike.");
                }
                else if (key == ConsoleKey.N)
                {
                    forceNormal = true;
                    forceSpike = false;
                    Console.WriteLine("[SIM] Forced normal readings.");
                }
                else if (key == ConsoleKey.Q)
                {
                    cts.Cancel();
                    break;
                }
            }
            Thread.Sleep(150);
        }
    });
}

while (!cts.IsCancellationRequested)
{
    if (!paused)
    {
        cycle++;
        var cycleSpike = forceSpike || (demoMode && cycle % 6 == 3);
        var cycleNormal = forceNormal || (demoMode && cycle % 6 != 3);
        forceSpike = false;

        foreach (var sensor in sensors)
        {
            var value = Math.Round(sensor.Baseline + (random.NextDouble() - 0.5) * sensor.Spread, 1);

            if (cycleSpike && sensor.SensorType == "Temperature")
                value = Math.Round((double)sensor.MaxThreshold + random.Next(3, 8), 1);
            else if (!cycleNormal && random.Next(1, 11) == 1)
                value = Math.Round((double)sensor.MaxThreshold + random.Next(2, 8), 1);

            var payload = new
            {
                value = (decimal)value,
                measuredAt = DateTime.UtcNow
            };

            try
            {
                var resp = await http.PostAsJsonAsync($"/sensors/{sensor.SensorCode}/readings", payload, cts.Token);
                var flag = (decimal)value > sensor.MaxThreshold || (decimal)value < sensor.MinThreshold ? " [OVER THRESHOLD]" : "";
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} POST /sensors/{sensor.SensorCode}/readings -> {(int)resp.StatusCode} ({value} {sensor.Unit}){flag}");
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Send failed for {sensor.SensorCode}: {ex.Message}");
            }
        }
    }

    try
    {
        await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), cts.Token);
    }
    catch (OperationCanceledException)
    {
        break;
    }
}

public record SimulatedSensor(
    string SensorCode,
    string Name,
    string SensorType,
    string Unit,
    string Location,
    decimal MinThreshold,
    decimal MaxThreshold,
    double Baseline,
    double Spread);
