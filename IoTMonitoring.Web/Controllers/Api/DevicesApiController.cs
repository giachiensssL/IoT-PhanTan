using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Controllers.Api;

[ApiController, Route("api/devices"), Authorize]
public class DevicesApiController : ControllerBase
{
    private readonly AppDbContext _db;
    public DevicesApiController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int page = 1, [FromQuery] int pageSize = 20)
    {
        var query = _db.Devices.AsNoTracking();
        var total = await query.CountAsync();
        var items = await query.OrderBy(x => x.DeviceCode).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();
        return Ok(new { total, page, pageSize, items });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var item = await _db.Devices.AsNoTracking().Include(x => x.Readings)
            .Include(x => x.Alerts).FirstOrDefaultAsync(x => x.Id == id);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(Device device)
    {
        if (!ModelState.IsValid || await _db.Devices.AnyAsync(x => x.DeviceCode == device.DeviceCode))
            return BadRequest("Mã thiết bị không hợp lệ hoặc đã tồn tại.");
        _db.Devices.Add(device);
        await _db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetById), new { id = device.Id }, device);
    }

    [HttpPut("{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(int id, Device input)
    {
        var device = await _db.Devices.FindAsync(id);
        if (device is null) return NotFound();
        if (await _db.Devices.AnyAsync(x => x.Id != id && x.DeviceCode == input.DeviceCode))
            return BadRequest("Mã thiết bị đã tồn tại.");
        device.DeviceCode = input.DeviceCode;
        device.Name = input.Name;
        device.Location = input.Location;
        device.Description = input.Description;
        device.DeviceType = input.DeviceType;
        device.IsEnabled = input.IsEnabled;
        await _db.SaveChangesAsync();
        return Ok(device);
    }

    [HttpDelete("{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(int id)
    {
        var device = await _db.Devices.FindAsync(id);
        if (device is null) return NotFound();
        device.IsEnabled = false;
        device.Status = "Offline";
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
