# DOCKER DEPLOYMENT GUIDE

## Prerequisites
- Docker Desktop / Docker Engine with Docker Compose v2 (`docker compose`).
- Copy `.env.example` to `.env` and set `MSSQL_SA_PASSWORD` to a strong password.

## Start Full Stack
```powershell
docker compose up --build
```

## Services & Ports
- **Web Dashboard & Sensor API**: `http://localhost:5044` (Health: `http://localhost:5044/health`)
- **RabbitMQ Management UI**: `http://localhost:15672` (`guest` / `guest`)
- **RabbitMQ AMQP**: `localhost:5672`
- **SQL Server**: `localhost:1433`
- **Mosquitto MQTT**: `localhost:1883`

## Stop & Clean
```powershell
docker compose down
# To remove persisted volumes as well:
docker compose down -v
```
