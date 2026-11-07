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
builder.Services.AddSingleton<IRabbitMqReadingPublisher, RabbitMqReadingPublisher>();
builder.Services.AddHostedService<RabbitMqNotificationService>();
builder.Services.AddHostedService<MqttIngestionService>();

var app = builder.Build();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapHub<SensorHub>("/sensorHub");
app.MapControllerRoute("default", "{controller=Dashboard}/{action=Index}/{id?}");

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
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
