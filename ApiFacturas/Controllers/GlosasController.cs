using Facturas.Core.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ApiFacturas.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class GlosasController : ControllerBase
{
    private readonly PostgresDbContext _pg;

    public GlosasController(PostgresDbContext pg) => _pg = pg;

    // GET api/glosas?page=1&pageSize=20&search=FEL...
    [HttpGet]
    public async Task<IActionResult> GetFacturas([FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null)
    {
        var query = _pg.FacturasGlosa.AsQueryable();
        
        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(f => f.CodigoFactura.Contains(search) || f.EmpresaObjecion.Contains(search));
        }
        
        var total = await query.CountAsync();

        var data = await query
            .OrderByDescending(f => f.FechaCreacion)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return Ok(new { total, page, pageSize, data });
    }

    [HttpGet("{codigoFactura}/motivos")]
    public async Task<IActionResult> GetMotivos(string codigoFactura)
    {
        var motivos = await _pg.MotivosGlosa
            .Where(m => m.CodigoFactura == codigoFactura)
            .OrderBy(m => m.Id)
            .ToListAsync();

        return Ok(motivos);
    }

    // --- CORREOS (REMITENTES) CRUD ---

    [HttpGet("correos")]
    public async Task<IActionResult> GetCorreos()
    {
        var correos = await _pg.CorreosGlosas
            .OrderBy(c => c.Aseguradora)
            .ToListAsync();
        return Ok(correos);
    }

    [HttpPost("correos")]
    public async Task<IActionResult> AddCorreo([FromBody] Facturas.Core.Models.CorreoGlosa correo)
    {
        correo.FechaRegistro = DateTime.UtcNow;
        correo.Estado = "Habilitado";
        _pg.CorreosGlosas.Add(correo);
        await _pg.SaveChangesAsync();
        return Ok(correo);
    }

    [HttpPut("correos/{id}/toggle")]
    public async Task<IActionResult> ToggleCorreo(int id)
    {
        var correo = await _pg.CorreosGlosas.FindAsync(id);
        if (correo == null) return NotFound();
        
        correo.Estado = correo.Estado == "Habilitado" ? "Deshabilitado" : "Habilitado";
        await _pg.SaveChangesAsync();
        return Ok(correo);
    }

    [HttpDelete("correos/{id}")]
    public async Task<IActionResult> DeleteCorreo(int id)
    {
        var correo = await _pg.CorreosGlosas.FindAsync(id);
        if (correo == null) return NotFound();

        _pg.CorreosGlosas.Remove(correo);
        await _pg.SaveChangesAsync();
        return Ok();
    }
}
