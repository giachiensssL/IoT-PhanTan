# TECHNICAL DEBT REPORT (PHASE 1)

## 1. Critical / High Severity

| ID | Area | Issue | Location | Recommended Fix |
|----|------|-------|----------|-----------------|
| TD-01 | Database | Uses `db.Database.EnsureCreated()` with no `Migrations/` folder; schema changes cannot be migrated safely. | `IoTMonitoring.Web/Program.cs:44` | Generate EF Core migrations and use `db.Database.Migrate()`. |
| TD-02 | RabbitMQ | `BasicNack(..., requeue: false)` drops failed messages permanently because no DLX/DLQ is configured. | `IoTMonitoring.Worker/MonitorWorker.cs:59`, `RabbitMqNotificationService.cs:108` | Configure `iot.sensor.dlx` and dead-letter queues. |
| TD-03 | RabbitMQ | `RabbitMqReadingPublisher` does not use Publisher Confirms; broker failures can be lost silently. | `IoTMonitoring.Web/Services/RabbitMqReadingPublisher.cs:38` | Enable `channel.ConfirmSelect()` and `WaitForConfirmsOrDie()`. |
| TD-04 | Worker | No alert deduplication: repeated out-of-range readings create duplicate `Alert` records and SignalR notifications. | `IoTMonitoring.Worker/MonitorWorker.cs:133-149` | Check for existing `Open` alert on the same sensor before inserting a new one. |
| TD-05 | DevOps | `.NET` services (`Web`, `Worker`, `Simulator`) have no `Dockerfile`s and are missing from `docker-compose.yml`. | `Infrastructure/docker-compose.yml` | Add multi-stage `Dockerfile`s and full Compose orchestration. |

---

## 2. Medium Severity

| ID | Area | Issue | Location | Recommended Fix |
|----|------|-------|----------|-----------------|
| TD-06 | Frontend | `window.initialReadings` passes `null` for non-matching sensor types, polluting Chart.js datasets. | `Index.cshtml:107-108`, `site.js:102,110` | Guard with `payload.temperature != null` (or filter by `sensorType`). |
| TD-07 | Frontend | History "All sensors" makes N+1 HTTP calls in `site.js`. | `site.js:185-194` | Add a unified `GET /sensors/readings` endpoint with pagination. |
| TD-08 | API | `SensorsController` lacks `PUT /sensors/{id}` / threshold update endpoint; `ConfigurationsApiController` only updates legacy `AlertConfiguration`. | `SensorsController.cs`, `ConfigurationsApiController.cs` | Add sensor update & threshold endpoints; align configuration UI. |
| TD-09 | Architecture | Dual legacy (`SensorReading`, `SensorDataApiController`) vs. new (`SensorMeasurement`, `SensorsController`) models cause confusion. | `DomainModels.cs`, `SensorDataApiController.cs` | Document legacy compatibility and route Analytics/History to `SensorMeasurements`. |
| TD-10 | Testing | Only 6 unit tests exist; no integration, RabbitMQ/SQL failure, or E2E tests. | `IoTMonitoring.Tests/SensorsAndWorkerTests.cs` | Add integration, failure-handling, and E2E tests. |

---

## 3. Low Severity

| ID | Area | Issue | Location | Recommended Fix |
|----|------|-------|----------|-----------------|
| TD-11 | Frontend | Static `"Hệ thống hoạt động"` badge in `_Layout.cshtml` ignores SignalR state. | `Views/Shared/_Layout.cshtml:35` | Bind badge to SignalR `onreconnecting`, `onreconnected`, `onclose`. |
| TD-12 | Database | `Alert` table lacks standalone indexes on `Status` and `TriggeredAt`. | `IoTMonitoring.Shared/Data/AppDbContext.cs` | Add indexes in `OnModelCreating` and include in initial migration. |
| TD-13 | Web | `UseHttpsRedirection()` in `Program.cs` can cause redirect issues behind HTTP-only Docker reverse proxies. | `IoTMonitoring.Web/Program.cs:32` | Conditionally enable HTTPS redirection or configure forwarded headers. |
