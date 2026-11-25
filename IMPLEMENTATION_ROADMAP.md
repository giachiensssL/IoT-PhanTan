# IMPLEMENTATION ROADMAP

This roadmap follows the priority order (P0 -> P1 -> P2 -> P3) to upgrade the existing project without breaking backward compatibility.

## Phase 1: Deep Source Code Audit (Current)
- Inspect all projects, controllers, worker, simulator, frontend, RabbitMQ, EF Core, and Docker setup.
- Produce `SYSTEM_AUDIT_REPORT.md`, `ARCHITECTURE_REVIEW.md`, `IMPLEMENTATION_ROADMAP.md`, and `TECHNICAL_DEBT_REPORT.md`.

## Phase 2 (P0): Database, EF Core Migrations & Backend Refactoring
- Add EF Core initial migration (`Migrations/`) and replace `EnsureCreated()` with `Migrate()` (with safe fallback/retry).
- Add missing indexes (`Alert.Status`, `Alert.TriggeredAt`, `Sensor.SensorType`).
- Extract application services from `SensorsController` (validation, DTOs, sensor/threshold update endpoints `PUT /sensors/{id}`, `PATCH /sensors/{id}/threshold`).
- Add global exception handling / ProblemDetails and `/health` endpoint.

## Phase 3 (P0): RabbitMQ Reliability & MonitorWorker Hardening
- Add Publisher Confirms and retry logic to `RabbitMqReadingPublisher`.
- Add Dead-Letter Exchange (`iot.sensor.dlx`) and Dead-Letter Queues (`iot.sensor.readings.dlq`, `iot.notification.dlq`).
- Add `MessageId` / idempotency check in `MonitorWorker` to prevent duplicate `SensorMeasurement` inserts.
- Implement alert deduplication & lifecycle (`Open` -> `Acknowledged` -> `Resolved`, auto-resolve or avoid spamming duplicate `Open` alerts for the same sensor).

## Phase 4 (P0): Dockerization & DevOps
- Create multi-stage `Dockerfile`s for `IoTMonitoring.Web`, `IoTMonitoring.Worker`, and `IoTMonitoring.Simulator`.
- Update root/infrastructure `docker-compose.yml` to orchestrate `sqlserver`, `rabbitmq`, `mosquitto`, `web`, `worker`, and `simulator` with healthchecks, `depends_on` conditions, `.env.example`, and persistent volumes.
- Verify `docker compose up --build`.

## Phase 5 (P1): SignalR & Simulator Enhancements
- Update `RabbitMqNotificationService` and `SensorHub` with connection lifecycle feedback.
- Update `site.js` to show real-time SignalR connection status (`Connected`, `Reconnecting`, `Disconnected`) and prevent duplicate event rendering.
- Upgrade `IoTMonitoring.Simulator` with configurable intervals, realistic patterns, and a clean demonstration scenario (normal -> spike -> alert -> recovery).

## Phase 6 (P2): Frontend Professional Redesign
- Fix `site.js` chart null-pollution bug and N+1 history query.
- Unify Industrial IoT SaaS navigation: Overview, Sensors, Real-time Monitoring, Analytics, Alerts, History, Device Management, System Settings.
- Add dedicated **Sensors** management view, **Analytics** view (using real `SensorMeasurements`), improved **Alerts** (Acknowledge/Resolve + filters), and improved **History** (pagination + CSV export).

## Phase 7 (P1/P3): Automated Testing & Final Documentation
- Expand `IoTMonitoring.Tests` with unit tests, API/EF Core integration tests, infrastructure failure tests, and E2E flow verification.
- Update `README.md`, `SYSTEM_ARCHITECTURE.md`, `API_DOCUMENTATION.md`, `DATABASE_DESIGN.md`, `DOCKER_GUIDE.md`, and `TEST_REPORT.md`.
