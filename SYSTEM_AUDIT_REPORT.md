# SYSTEM AUDIT REPORT (PHASE 1)

**Project:** IoT Sensor Monitoring System (`IoTMonitoringSystem.sln`)  
**Audit Date:** 2026-12-30  
**Scope:** Full read-only source code, infrastructure, test, and architecture audit prior to refactoring.

---

## 1. Executive Summary

The repository implements a distributed .NET 8 IoT Sensor Monitoring System using **ASP.NET Core MVC + Web API**, **RabbitMQ**, **Entity Framework Core + SQL Server**, **SignalR**, **Chart.js**, and a **console Simulator**.

- **Build Status:** `dotnet build --no-restore` succeeded (`0 Warning(s)`, `0 Error(s)`).
- **Test Status:** `dotnet test --no-build` passed (`6/6` passed in `IoTMonitoring.Tests`).
- **Docker Status:** Docker `26.1.4` is installed; `Infrastructure/docker-compose.yml` defines `rabbitmq`, `mosquitto`, and `sqlserver` only (currently not running; `.NET` projects are not containerized yet).

---

## 2. Investigation of Key Reported Inconsistencies

| # | Question | Verified Finding |
|---|----------|------------------|
| **A** | Is the frontend React or Razor/MVC? | **ASP.NET Core MVC + Razor Views (`.cshtml`) + Vanilla JS (`wwwroot/js/site.js`) + Bootstrap 5 + Chart.js 4.4.7 + SignalR 8.0.7.** No React (`package.json`, `.jsx`, `.tsx`) exists in the repository. |
| **B** | Is SQL Server properly configured and accessible? | Configured in `IoTMonitoring.Web/appsettings.json` and `IoTMonitoring.Worker/appsettings.json` (`Server=localhost;Database=IoTMonitoring;Integrated Security=True;...`). SQL Server container in `Infrastructure/docker-compose.yml` is not running; local runtime connectivity was not exercised in this read-only audit. |
| **C** | Do EF Core migrations exist and execute? | **No `Migrations/` directory exists.** `IoTMonitoring.Web/Program.cs` calls `db.Database.EnsureCreated()` at startup, which prevents schema evolution via `dotnet ef database update`. |
| **D** | Does Sensor API publish real messages to RabbitMQ? | **Yes (in code).** `SensorsController.IngestReading` (`POST /sensors/{id}/readings`) calls `RabbitMqReadingPublisher.PublishReading()`, publishing persistent JSON messages to `iot.sensor.readings`. |
| **E** | Does `MonitorWorker` consume and persist messages? | **Yes (in code).** `MonitorWorker` consumes `iot.sensor.readings` with manual ACK (`autoAck: false`), persists `SensorMeasurement` + `Alert` to `AppDbContext`, updates `Sensor`/`Device` status, and publishes events to `iot.sensor.events`. |
| **F** | Does SignalR send actual processed measurements and alerts? | **Yes (in code).** `RabbitMqNotificationService` consumes `reading.processed` and `alert.triggered` from `iot.sensor.events` (queue `iot.notification.service`) and broadcasts `ReceiveMeasurement` and `ReceiveAlert` via `IHubContext<SensorHub>` to group `"Dashboard"`. |
| **G** | Does the Simulator use the actual Sensor API? | **Yes.** `IoTMonitoring.Simulator/Program.cs` registers sensors via `POST /sensors` and posts readings via `POST /sensors/{sensorCode}/readings` every `PublishIntervalSeconds` (default 5s). |
| **H** | Are the 6 unit tests testing real business logic? | **Partially.** `SensorsAndWorkerTests.cs` tests `SensorsController` with EF Core `InMemory` + `FakePublisher` (3 facts) and `MonitorWorker.EvaluateThreshold` (3 theory cases). No integration, RabbitMQ, SQL Server, SignalR, or failure tests exist. |

---

## 3. Feature-by-Feature Audit Matrix

### Working & Verified (Build / Unit Test Verified)
- `SensorsController`: `POST /sensors`, `GET /sensors`, `GET /sensors/{id}`, `POST /sensors/{id}/readings`, `GET /sensors/{id}/readings/latest`, `GET /sensors/{id}/readings` (verified by build & 3 unit tests).
- `MonitorWorker.EvaluateThreshold`: Normal / Warning (below min) / Critical (above max) threshold evaluation (verified by 3 `[Theory]` tests).
- Solution compilation across all 5 projects (`Shared`, `Web`, `Worker`, `Simulator`, `Tests`).

### Implemented But Not End-to-End Verified (Requires Live Infra)
- `RabbitMqReadingPublisher` -> RabbitMQ `iot.sensor.readings` -> `MonitorWorker` -> SQL Server -> `iot.sensor.events` -> `RabbitMqNotificationService` -> `SensorHub` -> Dashboard.
- `IoTMonitoring.Simulator` end-to-end telemetry loop.
- `DashboardController` Razor views (`Index`, `Devices`, `Monitor`, `History`, `Alerts`, `Settings`) and `AccountController` cookie auth.
- `MqttIngestionService` (legacy/parallel MQTT path for `iot/devices/+/data` and `+/status`).

### Partially Implemented
- **Docker Compose (`Infrastructure/docker-compose.yml`):** Only `rabbitmq`, `mosquitto`, and `sqlserver` are defined. `Web`, `Worker`, and `Simulator` lack `Dockerfile`s and Compose service definitions.
- **Automated Testing:** 6 unit tests exist; missing validation edge-case tests, integration tests, infrastructure failure tests, and E2E tests.
- **Alert Management & Threshold Updates:** `ConfigurationsApiController` updates legacy `AlertConfiguration` (device-level temp/humidity), while `MonitorWorker` evaluates `Sensor.MinThreshold` / `Sensor.MaxThreshold`. No `PUT /sensors/{id}` or threshold update endpoint exists on `SensorsController`.

### Broken / Defects Discovered
1. **Chart null-pollution bug (`site.js` & `Index.cshtml`):** `Index.cshtml` serializes `temperature: null` for Humidity measurements and `humidity: null` for Temperature measurements. In `site.js`, `payload.temperature !== undefined` evaluates `true` for `null`, pushing `null` points into Chart.js datasets.
2. **N+1 HTTP fan-out in History UI (`site.js`):** Selecting "Tất cả cảm biến" triggers `Promise.all(sensors.map(...))` instead of a single paginated query.
3. **Silent message loss on error:** `MonitorWorker` and `RabbitMqNotificationService` call `BasicNack(..., requeue: false)` without a Dead-Letter Exchange/Queue (DLX/DLQ).
4. **No alert deduplication:** Consecutive out-of-threshold readings create a new `Alert` row on every single reading.
5. **Static header connection indicator (`_Layout.cshtml`):** Displays `"Hệ thống hoạt động"` statically instead of reflecting live SignalR connection state.

### Missing Features
- EF Core `Migrations/` (currently using `EnsureCreated()`).
- Dedicated **Sensors Management** page and **Analytics** page (from `SensorMeasurements` rather than legacy `SensorReadings`).
- RabbitMQ **Publisher Confirms**, **DLX/DLQ**, and message **idempotency**.
- `.NET` multi-stage `Dockerfile`s and full-stack `docker-compose.yml`.
- Health check endpoints (`/health`) for Web/Worker.
