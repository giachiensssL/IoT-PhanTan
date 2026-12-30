# DATABASE DESIGN

- **Engine**: Microsoft SQL Server (EF Core 8.0.20, migrations in `IoTMonitoring.Shared/Data/Migrations`).
- **Startup**: `IoTMonitoring.Web/Program.cs` runs `db.Database.Migrate()` with automatic retry (10 attempts, 3s interval).

## Core Tables (`AppDbContext`)
- `Users`: Cookie authentication accounts (`Username` unique index).
- `Devices`: Physical IoT nodes (`DeviceCode` unique index).
- `Sensors`: Individual sensors (`SensorCode` unique index, `SensorType` index, `MinThreshold`, `MaxThreshold`, `LastValue`, `LastMeasuredAt`).
- `SensorMeasurements`: Time-series readings (`(SensorId, MeasuredAt)` index, `MessageId` unique index for idempotency).
- `Alerts`: Threshold alerts (`(SensorId, TriggeredAt)`, `(DeviceId, TriggeredAt)`, `Status`, `TriggeredAt` indexes; lifecycle `Open` -> `Acknowledged` -> `Resolved`).
- `AlertConfigurations`, `DeviceStatusLogs`, `SensorReadings`: Legacy/device-level compatibility tables.
