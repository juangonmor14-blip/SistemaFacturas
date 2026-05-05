using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;

namespace ApiFacturas.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IConfiguration _config;

    public AuthController(IConfiguration config)
    {
        _config = config;
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var adminPassword = _config["Security:AdminPassword"];
        
        if (string.IsNullOrEmpty(request.Password) || request.Password != adminPassword)
        {
            return Unauthorized(new { message = "Contraseña incorrecta" });
        }

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.Name, "Admin")
        };

        var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

        var authProperties = new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) // Session duration
        };

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme, 
            new ClaimsPrincipal(claimsIdentity), 
            authProperties);

        return Ok(new { message = "Autenticado correctamente" });
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Ok(new { message = "Sesión cerrada" });
    }

    [HttpGet("check")]
    public IActionResult Check()
    {
        if (User.Identity != null && User.Identity.IsAuthenticated)
        {
            return Ok(new { authenticated = true });
        }
        
        return Unauthorized();
    }
}

public class LoginRequest
{
    public string Password { get; set; } = string.Empty;
}
