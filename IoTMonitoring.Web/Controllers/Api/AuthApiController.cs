using System.Security.Claims;
using IoTMonitoring.Shared.Data;
using IoTMonitoring.Shared.Models;
using IoTMonitoring.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IoTMonitoring.Web.Controllers.Api;

[ApiController, Route("api/auth")]
public class AuthApiController : ControllerBase
{
    private readonly AppDbContext _db;
    public AuthApiController(AppDbContext db) => _db = db;

    [HttpPost("login"), AllowAnonymous]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await _db.Users.FirstOrDefaultAsync(x => x.Username == request.Username && x.IsActive);
        if (user is null || !PasswordService.Verify(request.Password, user.PasswordHash))
            return Unauthorized();
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim("DisplayName", user.DisplayName)
        };
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
        return Ok(new { user.Username, user.DisplayName, user.Role });
    }

    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var username = User.Identity?.Name;
        var user = await _db.Users.FirstOrDefaultAsync(x => x.Username == username);
        if (user is null || !PasswordService.Verify(request.CurrentPassword, user.PasswordHash))
            return BadRequest("Mật khẩu hiện tại không đúng.");
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            return BadRequest("Mật khẩu mới phải có ít nhất 8 ký tự.");
        user.PasswordHash = PasswordService.Hash(request.NewPassword);
        await _db.SaveChangesAsync();
        return Ok();
    }

    public record LoginRequest(string Username, string Password);
    public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
}
