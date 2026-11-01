using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace IoTMonitoring.Web.Models;

public class User
{
    public int Id { get; set; }
    [Required, MaxLength(100)] public string Username { get; set; } = "";
    [Required, MaxLength(100)] public string DisplayName { get; set; } = "";
    [Required, MaxLength(256)] public string PasswordHash { get; set; } = "";
    [Required, MaxLength(20)] public string Role { get; set; } = "Viewer";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Device
{
    public int Id { get; set; }
    [Required, MaxLength(50)] public string DeviceCode { get; set; } = "";
    [Required, MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(100)] public string Location { get; set; } = "";
    [MaxLength(500)] public string Description { get; set; } = "";
    [MaxLength(50)] public string DeviceType { get; set; } = "DHT22";
    public bool IsEnabled { get; set; } = true;
    [MaxLength(20)] public string Status { get; set; } = "Offline";
    public DateTime? LastSeenAt { get; set; }
    public ICollection<Sensor> Sensors { get; set; } = new List<Sensor>();
    public ICollection<SensorReading> Readings { get; set; } = new List<SensorReading>();
    public ICollection<Alert> Alerts { get; set; } = new List<Alert>();
    public ICollection<DeviceStatusLog> StatusLogs { get; set; } = new List<DeviceStatusLog>();
}

public class Sensor
{
    public int Id { get; set; }
    public int DeviceId { get; set; }
    [Required, MaxLength(50)] public string SensorType { get; set; } = "";
    [MaxLength(20)] public string Unit { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public Device? Device { get; set; }
}

public class SensorReading
{
    public long Id { get; set; }
    public int DeviceId { get; set; }
    [Column(TypeName = "decimal(6,2)")] public decimal Temperature { get; set; }
    [Column(TypeName = "decimal(6,2)")] public decimal Humidity { get; set; }
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(20)] public string Status { get; set; } = "Normal";
    public Device? Device { get; set; }
}

public class AlertConfiguration
{
    public int Id { get; set; }
    public int? DeviceId { get; set; }
    [Column(TypeName = "decimal(6,2)")] public decimal TemperatureMin { get; set; } = 18;
    [Column(TypeName = "decimal(6,2)")] public decimal TemperatureMax { get; set; } = 35;
    [Column(TypeName = "decimal(6,2)")] public decimal HumidityMin { get; set; } = 30;
    [Column(TypeName = "decimal(6,2)")] public decimal HumidityMax { get; set; } = 70;
    public bool IsActive { get; set; } = true;
    public Device? Device { get; set; }
}

public class Alert
{
    public long Id { get; set; }
    public int DeviceId { get; set; }
    [MaxLength(50)] public string AlertType { get; set; } = "";
    [MaxLength(500)] public string Message { get; set; } = "";
    [Column(TypeName = "decimal(6,2)")] public decimal ActualValue { get; set; }
    [Column(TypeName = "decimal(6,2)")] public decimal ThresholdValue { get; set; }
    [MaxLength(20)] public string Severity { get; set; } = "Warning";
    [MaxLength(20)] public string Status { get; set; } = "Open";
    public DateTime TriggeredAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    [MaxLength(1000)] public string? ResolutionNote { get; set; }
    public Device? Device { get; set; }
}

public class DeviceStatusLog
{
    public long Id { get; set; }
    public int DeviceId { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "Offline";
    public DateTime RecordedAt { get; set; } = DateTime.UtcNow;
    [MaxLength(500)] public string? Message { get; set; }
    public Device? Device { get; set; }
}
