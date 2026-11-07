# Đề tài 06 - Hệ thống giám sát cảm biến IoT

Hệ thống tiếp nhận dữ liệu từ nhiều cảm biến giả lập, đưa vào hàng đợi RabbitMQ để xử lý, lưu trữ vào SQL Server, phát cảnh báo khi vượt ngưỡng và hiển thị trạng thái gần thời gian thực qua SignalR.

## Kiến trúc hệ thống

```text
Sensor Clients (Simulator) -> Sensor API (Web) -> RabbitMQ -> Monitor Worker -> Database (SQL Server)
                                                      |
                                                      +-> Notification Service (Web) -> Dashboard Client (SignalR)
```

### Các thành phần chính
- **`IoTMonitoring.Shared`**: Domain models (`Sensor`, `SensorMeasurement`, `Device`, `Alert`, ...), `AppDbContext` và RabbitMQ contracts (`SensorReadingQueuedMessage`, `ReadingProcessedEvent`, `ThresholdAlertEvent`).
- **`IoTMonitoring.Web`**:
  - **Sensor API**: `POST /sensors`, `POST /sensors/{id}/readings`, `GET /sensors`, `GET /sensors/{id}/readings/latest`, `GET /sensors/{id}/readings`.
  - **Notification Service**: `RabbitMqNotificationService` lắng nghe sự kiện từ RabbitMQ và đẩy cảnh báo / dữ liệu đo realtime qua SignalR (`/sensorHub`).
  - **Dashboard Client**: Giao diện Razor theo dõi trực quan trạng thái, biểu đồ và cảnh báo.
- **`IoTMonitoring.Worker`**: **Monitor Worker** tiêu thụ dữ liệu từ hàng đợi `iot.sensor.readings`, kiểm tra ngưỡng cảnh báo, lưu `SensorMeasurement` và `Alert` vào SQL Server, và phát sự kiện lên RabbitMQ exchange `iot.sensor.events`.
- **`IoTMonitoring.Simulator`**: **Sensor Clients** giả lập nhiều cảm biến gửi dữ liệu định kỳ tới Sensor API qua HTTP.

## Chạy hạ tầng (RabbitMQ + SQL Server)

```powershell
Copy-Item .env.example .env
# Đặt mật khẩu SQL Server trong .env
docker compose --env-file .env -f Infrastructure/docker-compose.yml up -d
```

- RabbitMQ Management UI: `http://localhost:15672` (`guest` / `guest`)
- SQL Server: `localhost,1433`

## Chạy các dịch vụ

1. **Sensor API & Dashboard & Notification Service (`IoTMonitoring.Web`)**:
```powershell
dotnet run --project .\IoTMonitoring.Web\IoTMonitoring.Web.csproj
```
Mở `http://localhost:5044` (tài khoản mặc định: `admin` / `Admin@123`).

2. **Monitor Worker (`IoTMonitoring.Worker`)**:
```powershell
dotnet run --project .\IoTMonitoring.Worker\IoTMonitoring.Worker.csproj
```

3. **Sensor Clients Simulator (`IoTMonitoring.Simulator`)**:
```powershell
dotnet run --project .\IoTMonitoring.Simulator\IoTMonitoring.Simulator.csproj
```

## API tối thiểu (Đề tài 06)

- `POST /sensors` — Đăng ký cảm biến mới (mã, tên, loại, đơn vị, vị trí, ngưỡng `minThreshold` / `maxThreshold`).
- `POST /sensors/{id}/readings` — Tiếp nhận dữ liệu đo (`value`, `measuredAt`) và đưa vào hàng đợi RabbitMQ (`202 Accepted`). `{id}` hỗ trợ cả `Id` số nguyên hoặc `SensorCode`.
- `GET /sensors` — Danh sách tất cả cảm biến.
- `GET /sensors/{id}/readings/latest` — Tra cứu dữ liệu đo gần nhất của cảm biến (kèm ngưỡng và trạng thái cảnh báo).
- `GET /sensors/{id}/readings?from=...&to=...` — Tra cứu lịch sử dữ liệu đo theo khoảng thời gian.

SignalR Hub: `/sensorHub` (events: `ReceiveMeasurement`, `ReceiveAlert`).
