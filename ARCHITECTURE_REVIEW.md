# ARCHITECTURE REVIEW (PHASE 1)

## 1. Solution Structure

`IoTMonitoringSystem.sln` contains 5 `.NET 8` projects:

| Project | Type | Role |
|---------|------|------|
| `IoTMonitoring.Shared` | Class Library | EF Core `AppDbContext`, domain entities (`DomainModels.cs`), RabbitMQ constants/contracts/helper (`RabbitMqMessaging.cs`). |
| `IoTMonitoring.Web` | ASP.NET Core MVC + Web API | Sensor API (`/sensors/*`), legacy APIs (`/api/*`), Razor Dashboard (`/Dashboard/*`), SignalR Hub (`/sensorHub`), `RabbitMqReadingPublisher`, `RabbitMqNotificationService`, `MqttIngestionService`. |
| `IoTMonitoring.Worker` | .NET Worker Service | `MonitorWorker` consuming `iot.sensor.readings`, evaluating thresholds, persisting to SQL Server, publishing to `iot.sensor.events`. |
| `IoTMonitoring.Simulator` | Console App | Simulates 7 sensors calling `POST /sensors` and `POST /sensors/{code}/readings`. |
| `IoTMonitoring.Tests` | xUnit Test Project | Unit tests (`SensorsAndWorkerTests.cs`). |

---

## 2. Actual Data & Message Flow

```text
IoTMonitoring.Simulator (HTTP)
        |
        v
SensorsController (POST /sensors/{id}/readings)
        |  [Validates sensor & payload]
        v
RabbitMqReadingPublisher
        |  [Direct publish to default exchange, routingKey = "iot.sensor.readings"]
        v
RabbitMQ Queue: iot.sensor.readings (durable: true)
        |
        v
MonitorWorker (IoTMonitoring.Worker)
        |  [BasicQos(prefetch=10), manual ACK/NACK]
        +---> SQL Server (AppDbContext):
        |       - Insert SensorMeasurement
        |       - Update Sensor (Status, AlertStatus, LastValue, LastMeasuredAt)
        |       - Update Device (Status, LastSeenAt)
        |       - Insert Alert (if EvaluateThreshold returns isAlert=true)
        |
        +---> RabbitMQ Topic Exchange: iot.sensor.events (durable: true)
                |-- routingKey: "reading.processed"  (ReadingProcessedEvent)
                |-- routingKey: "alert.triggered"    (ThresholdAlertEvent)
                        |
                        v
        RabbitMQ Queue: iot.notification.service (durable: true)
                        |
                        v
        RabbitMqNotificationService (IoTMonitoring.Web)
                        |
                        v
        SignalR SensorHub (Group: "Dashboard")
                |-- "ReceiveMeasurement"
                |-- "ReceiveAlert"
                        |
                        v
        Browser Client (Razor Views + site.js + Chart.js)
```

---

## 3. Architectural Inconsistencies & Observations

1. **Dual Data Model (Legacy vs. Current):**
   - **Legacy path:** `Device` -> `SensorReading` (combined Temp/Hum columns) -> `MqttIngestionService` -> `SensorDataApiController` (`/api/sensor-data/*`) -> `AlertConfiguration`.
   - **Current RabbitMQ path:** `Sensor` -> `SensorMeasurement` (generic value/unit/thresholds) -> `SensorsController` (`/sensors/*`) -> `MonitorWorker` -> `Alert`.
   - **Impact:** `ConfigurationsApiController` and `SensorDataApiController.Statistics` query legacy tables (`AlertConfigurations`, `SensorReadings`) instead of `Sensors` / `SensorMeasurements`.

2. **Frontend Stack:**
   - Implemented as **server-rendered ASP.NET Core MVC Razor Views** (`_Layout.cshtml`, `Dashboard/*.cshtml`) enhanced with **Vanilla JS (`site.js`)**, **SignalR**, and **Chart.js**.
   - Keeping Razor + JS avoids an unnecessary rewrite to React while allowing clean modularization of `site.js` and new views (`Sensors`, `Analytics`).

3. **RabbitMQ Topology Gaps:**
   - No **Dead-Letter Exchange (`iot.sensor.dlx`) / Dead-Letter Queue (`iot.sensor.readings.dlq`)**.
   - `RabbitMqReadingPublisher` does not enable **Publisher Confirms** (`ConfirmSelect()`).
   - No `MessageId` / idempotency key on `SensorReadingQueuedMessage`.

4. **Database & Migrations:**
   - `AppDbContext` defines indexes on `(SensorId, MeasuredAt)`, `(DeviceId, RecordedAt)`, `(DeviceId, TriggeredAt)`, `(SensorId, TriggeredAt)`, but **lacks** indexes on `Alert.Status` and `Alert.TriggeredAt` alone, and uses `EnsureCreated()` instead of EF Core Migrations.
