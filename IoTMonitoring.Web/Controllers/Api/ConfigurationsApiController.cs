using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Controllers.Api;

[ApiController, Route("api/configurations"), Authorize]
public class ConfigurationsApiController : ControllerBase
{
    private readonly AppDbContext _db;
    public ConfigurationsApiController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> Get()
        => Ok(await _db.AlertConfigurations.AsNoTracking().Include(x => x.Device).ToListAsync());

    [HttpPut("{id:int}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(int id, AlertConfiguration input)
    {
        var config = await _db.AlertConfigurations.FindAsync(id);
        if (config is null) return NotFound();
        if (input.TemperatureMin >= input.TemperatureMax || input.HumidityMin >= input.HumidityMax)
            return BadRequest("Ngưỡng tối thiểu phải nhỏ hơn ngưỡng tối đa.");
        config.TemperatureMin = input.TemperatureMin;
        config.TemperatureMax = input.TemperatureMax;
        config.HumidityMin = input.HumidityMin;
        config.HumidityMax = input.HumidityMax;
        config.IsActive = input.IsActive;
        await _db.SaveChangesAsync();
        return Ok(config);
    }
}
