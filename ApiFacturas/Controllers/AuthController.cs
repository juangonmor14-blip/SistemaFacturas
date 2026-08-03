using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Facturas.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace ApiFacturas.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IConfiguration _config;
    private readonly SqlServerDbContext _sql;

    public AuthController(IConfiguration config, SqlServerDbContext sql)
    {
        _config = config;
        _sql = sql;
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var adminPassword = _config["Security:AdminPassword"];
        
        if (string.IsNullOrEmpty(request.Password) || request.Password != adminPassword)
        {
            return Unauthorized(new { message = "Contraseña de sistema incorrecta" });
        }

        if (string.IsNullOrEmpty(request.Usuario))
        {
            return BadRequest(new { message = "El usuario es obligatorio" });
        }

        // Consultar T_Funcionarios en el ERP
        var funcionario = await _sql.Funcionarios
            .FirstOrDefaultAsync(f => f.Usuario == request.Usuario);

        if (funcionario == null)
        {
            return Unauthorized(new { message = $"El usuario '{request.Usuario}' no existe en el sistema ERP." });
        }

        if (funcionario.Activo != "S")
        {
            return Unauthorized(new { message = $"El usuario '{request.Usuario}' está inactivo en el sistema ERP." });
        }

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.Name, request.Usuario),
            new Claim(ClaimTypes.NameIdentifier, funcionario.Cod_Funcionario.ToString())
        };

        if (request.Usuario.ToLower() == "juanp002")
        {
            claims.Add(new Claim(ClaimTypes.Role, "Admin"));
        }
        else
        {
            claims.Add(new Claim(ClaimTypes.Role, "Auditor"));
        }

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
            return Ok(new { 
                authenticated = true, 
                usuario = User.Identity.Name,
                codFuncionario = User.FindFirst(ClaimTypes.NameIdentifier)?.Value,
                rol = User.FindFirst(ClaimTypes.Role)?.Value ?? "Auditor"
            });
        }
        
        return Unauthorized();
    }
}

public class LoginRequest
{
    public string Usuario { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}
