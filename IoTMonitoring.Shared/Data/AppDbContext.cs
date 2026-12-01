using IoTMonitoring.Shared.Models;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Shared.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Sensor> Sensors => Set<Sensor>();
    public DbSet<SensorMeasurement> SensorMeasurements => Set<SensorMeasurement>();
    public DbSet<SensorReading> SensorReadings => Set<SensorReading>();
    public DbSet<AlertConfiguration> AlertConfigurations => Set<AlertConfiguration>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<DeviceStatusLog> DeviceStatusLogs => Set<DeviceStatusLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(x => x.Username).IsUnique();
        b.Entity<Device>().HasIndex(x => x.DeviceCode).IsUnique();
        b.Entity<Sensor>().HasIndex(x => x.SensorCode).IsUnique();
        b.Entity<Sensor>().HasIndex(x => x.SensorType);
        b.Entity<SensorMeasurement>().HasIndex(x => new { x.SensorId, x.MeasuredAt });
        b.Entity<SensorMeasurement>().HasIndex(x => x.MessageId).IsUnique();
        b.Entity<SensorReading>().HasIndex(x => new { x.DeviceId, x.RecordedAt });
        b.Entity<Alert>().HasIndex(x => new { x.DeviceId, x.TriggeredAt });
        b.Entity<Alert>().HasIndex(x => new { x.SensorId, x.TriggeredAt });
        b.Entity<Alert>().HasIndex(x => x.Status);
        b.Entity<Alert>().HasIndex(x => x.TriggeredAt);
        b.Entity<DeviceStatusLog>().HasIndex(x => new { x.DeviceId, x.RecordedAt });

        b.Entity<Sensor>().HasOne(x => x.Device).WithMany(x => x.Sensors).HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<SensorMeasurement>().HasOne(x => x.Sensor).WithMany(x => x.Measurements).HasForeignKey(x => x.SensorId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<SensorReading>().HasOne(x => x.Device).WithMany(x => x.Readings).HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Alert>().HasOne(x => x.Device).WithMany(x => x.Alerts).HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Alert>().HasOne(x => x.Sensor).WithMany().HasForeignKey(x => x.SensorId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<AlertConfiguration>().HasOne(x => x.Device).WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<DeviceStatusLog>().HasOne(x => x.Device).WithMany(x => x.StatusLogs).HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
    }
}
