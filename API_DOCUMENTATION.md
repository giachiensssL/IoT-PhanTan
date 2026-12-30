# API DOCUMENTATION

## Sensor API (`/sensors`)
| Method | Endpoint | Description |
|--------|----------|-------------|
| `POST` | `/sensors` | Register a new sensor (`201 Created`, `400` invalid thresholds, `409` duplicate code) |
| `GET` | `/sensors` | List active sensors (optional `?sensorType=...&includeInactive=true`) |
| `GET` | `/sensors/{id}` | Get sensor by numeric `Id` or `SensorCode` |
| `PUT` | `/sensors/{id}` | Update sensor metadata, thresholds, and active state |
| `PATCH` | `/sensors/{id}/threshold` | Update `MinThreshold` and `MaxThreshold` |
| `DELETE` | `/sensors/{id}` | Soft-deactivate sensor (`204 No Content`) |
| `POST` | `/sensors/{id}/readings` | Ingest reading into RabbitMQ (`202 Accepted`, `503` if broker unavailable) |
| `GET` | `/sensors/{id}/readings/latest` | Get latest persisted measurement for a sensor |
| `GET` | `/sensors/{id}/readings` | Paginated history for a sensor (`from`, `to`, `page`, `pageSize`) |
| `GET` | `/sensors/readings` | Unified paginated history across all sensors |
| `GET` | `/sensors/analytics` | Aggregated `count`, `alertCount`, `average`, `min`, `max` from `SensorMeasurements` |

## Alerts, Devices & Health
- `GET /api/alerts` (filters: `status`, `severity`, `sensorCode`, `from`, `to`, `page`, `pageSize`)
- `PUT /api/alerts/{id}/acknowledge` (Admin)
- `PUT /api/alerts/{id}/resolve` (Admin)
- `GET /api/devices`, `POST /api/devices`, `PUT /api/devices/{id}`, `DELETE /api/devices/{id}`
- `GET /health` (Database & RabbitMQ connectivity check)
