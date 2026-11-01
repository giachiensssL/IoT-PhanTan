# IoT SMART ENVIRONMENT MONITORING

Hệ thống giám sát nhiệt độ và độ ẩm môi trường bằng ASP.NET Core, MQTT, SQL Server và SignalR.

## Kiến trúc

`IoT Simulator -> Eclipse Mosquitto -> ASP.NET Core Backend -> SQL Server -> SignalR -> Razor Dashboard`

## Chạy bằng Docker

```powershell
Copy-Item .env.example .env
# Dat mat khau moi trong .env
docker compose --env-file .env -f Infrastructure/docker-compose.yml up -d
```

## Chạy backend

```powershell
dotnet run --project .\IoTMonitoring.Web\IoTMonitoring.Web.csproj
```

Mở `https://localhost:xxxx` hoặc URL HTTP được console hiển thị.

Tài khoản mặc định:
- Admin: `admin` / `Admin@123`

## Chạy simulator

```powershell
dotnet run --project .\IoTMonitoring.Simulator\IoTMonitoring.Simulator.csproj
```

## API chính

- `POST /api/auth/login`
- `GET /api/devices`
- `GET /api/sensor-data/latest`
- `GET /api/sensor-data/history`
- `GET /api/sensor-data/statistics`
- `GET /api/alerts`
- `PUT /api/alerts/{id}/resolve`
- `GET /api/configurations`
- `PUT /api/configurations/{id}`

SignalR Hub: `/sensorHub`
