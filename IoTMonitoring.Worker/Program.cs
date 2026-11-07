using IoTMonitoring.Shared.Data;
using IoTMonitoring.Worker;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("SqlServer")));

builder.Services.AddHostedService<MonitorWorker>();

var host = builder.Build();
host.Run();
