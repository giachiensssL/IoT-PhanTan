# SYSTEM ARCHITECTURE

## Overview
The IoT Sensor Monitoring System is an event-driven distributed .NET 8 platform consisting of:
- **IoTMonitoring.Web**: ASP.NET Core MVC + Web API + SignalR Hub (`/sensorHub`) + `RabbitMqNotificationService`.
- **IoTMonitoring.Worker**: Background worker consuming RabbitMQ messages, persisting measurements/alerts to SQL Server, and publishing domain events.
- **IoTMonitoring.Simulator**: Console client simulating 7 multi-type sensors via HTTP REST API.
- **IoTMonitoring.Shared**: EF Core `AppDbContext`, domain entities, migrations, and RabbitMQ topology/contracts.

## RabbitMQ Topology
- **Dead-Letter Exchange**: `iot.sensor.dlx` (Direct, durable)
  - `iot.sensor.readings.dlq` (bound with routing key `iot.sensor.readings`)
  - `iot.notification.dlq` (bound with routing key `iot.notification.service`)
- **Ingestion Queue**: `iot.sensor.readings` (durable, DLX = `iot.sensor.dlx`)
- **Events Exchange**: `iot.sensor.events` (Topic, durable)
  - Routing key `reading.processed` -> `ReadingProcessedEvent`
  - Routing key `alert.triggered` -> `ThresholdAlertEvent`
- **Notification Queue**: `iot.notification.service` (durable, DLX = `iot.sensor.dlx`, bound to `reading.processed` and `alert.triggered`)
