using IoTMonitoring.Shared.Data;
using IoTMonitoring.Web.Hubs;
using IoTMonitoring.Shared.Models;
using IoTMonitoring.Web.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddSignalR();
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("SqlServer")));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();
builder.Services.AddScoped<ISensorService, SensorService>();
builder.Services.AddSingleton<IRabbitMqReadingPublisher, RabbitMqReadingPublisher>();
builder.Services.AddHostedService<RabbitMqNotificationService>();
builder.Services.AddHostedService<MqttIngestionService>();

var app = builder.Build();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (app.Configuration.GetValue("EnableHttpsRedirection", false))
    app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", async (AppDbContext db, IConfiguration cfg) =>
{
    var dbOk = false;
    try { dbOk = await db.Database.CanConnectAsync(); } catch { }

    var mqOk = false;
    try
    {
        var factory = IoTMonitoring.Shared.Messaging.RabbitMqHelper.CreateConnectionFactory(cfg);
        using var conn = factory.CreateConnection();
        mqOk = conn.IsOpen;
    }
    catch { }

    var status = dbOk && mqOk ? "Healthy" : "Degraded";
    return Results.Ok(new { status, database = dbOk, rabbitmq = mqOk, timestamp = DateTime.UtcNow });
});

app.MapHub<SensorHub>("/sensorHub");
app.MapControllerRoute("default", "{controller=Dashboard}/{action=Index}/{id?}");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    for (var attempt = 1; attempt <= 10; attempt++)
    {
        try
        {
            if (db.Database.IsSqlServer())
            {
                db.Database.ExecuteSqlRaw("""
                    IF OBJECT_ID(N'[Users]', N'U') IS NOT NULL
                    BEGIN
                        IF OBJECT_ID(N'[__EFMigrationsHistory]', N'U') IS NULL
                            CREATE TABLE [__EFMigrationsHistory] (
                                [MigrationId] nvarchar(150) NOT NULL,
                                [ProductVersion] nvarchar(32) NOT NULL,
                                CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
                            );
                        IF COL_LENGTH(N'[SensorMeasurements]', N'MessageId') IS NULL
                            ALTER TABLE [SensorMeasurements] ADD [MessageId] nvarchar(64) NULL;
                        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SensorMeasurements_MessageId' AND object_id = OBJECT_ID(N'[SensorMeasurements]'))
                            EXEC(N'CREATE UNIQUE INDEX [IX_SensorMeasurements_MessageId] ON [SensorMeasurements] ([MessageId]) WHERE [MessageId] IS NOT NULL');
                        IF NOT EXISTS (SELECT 1 FROM [__EFMigrationsHistory] WHERE [MigrationId] = N'20261230021716_InitialCreate')
                            INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
                            VALUES (N'20261230021716_InitialCreate', N'8.0.20');
                    END
                """);
            }
            db.Database.Migrate();
            break;
        }
        catch (Exception ex) when (attempt < 10)
        {
            logger.LogWarning(ex, "Database not ready (attempt {Attempt}/10). Retrying in 3s...", attempt);
            Thread.Sleep(3000);
        }
    }
    if (!db.Users.Any())
        db.Users.Add(new User
        {
            Username = "admin",
            DisplayName = "Administrator",
            PasswordHash = PasswordService.Hash("Admin@123"),
            Role = "Admin"
        });
    if (!db.Devices.Any())
        db.Devices.AddRange(
            new Device { DeviceCode = "DEVICE_001", Name = "Phòng khách", Location = "Tầng 1", Status = "Offline" },
            new Device { DeviceCode = "DEVICE_002", Name = "Phòng làm việc", Location = "Tầng 2", Status = "Offline" },
            new Device { DeviceCode = "DEVICE_003", Name = "Phòng máy chủ", Location = "Tầng 3", Status = "Offline" });
    db.SaveChanges();
    foreach (var device in db.Devices.Where(x => x.IsEnabled))
    {
        if (!db.Sensors.Any(x => x.DeviceId == device.Id))
            db.Sensors.AddRange(
                new Sensor
                {
                    DeviceId = device.Id,
                    SensorCode = $"{device.DeviceCode}_TEMP",
                    Name = $"Nhiệt độ {device.Name}",
                    SensorType = "Temperature",
                    Unit = "°C",
                    Location = device.Location,
                    MinThreshold = 18,
                    MaxThreshold = 35
                },
                new Sensor
                {
                    DeviceId = device.Id,
                    SensorCode = $"{device.DeviceCode}_HUM",
                    Name = $"Độ ẩm {device.Name}",
                    SensorType = "Humidity",
                    Unit = "%",
                    Location = device.Location,
                    MinThreshold = 30,
                    MaxThreshold = 70
                });
    }
    if (!db.AlertConfigurations.Any(x => x.DeviceId == null))
        db.AlertConfigurations.Add(new AlertConfiguration());
    db.SaveChanges();
}

app.Run();
