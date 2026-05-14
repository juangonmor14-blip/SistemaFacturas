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
    private readonly SqlServerDbContext _sql;

    public GlosasController(PostgresDbContext pg, SqlServerDbContext sql)
    {
        _pg  = pg;
        _sql = sql;
    }

    // GET api/glosas?page=1&pageSize=20&search=FEL...
    [HttpGet]
    public async Task<IActionResult> GetFacturas([FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null)
    {
        var query = _pg.FacturasGlosa.AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(f => f.CodigoFactura.Contains(search) || f.EmpresaObjecion!.Contains(search));

        var total = await query.CountAsync();

        var facturas = await query
            .OrderByDescending(f => f.FechaCreacion)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        // ─────────────────────────────────────────────────────────────────────
        // CONSULTA MASIVA A SQL SERVER — equivalente exacto a obtener_objeciones_masivo del Python
        // Para cada factura: limpia el prefijo (codigo[3:]) y determina id_sucursal (FFE=2, otro=1)
        // Luego busca en T_Objeciones_Detalle_EF JOIN T_Factura_EF en batch
        // ─────────────────────────────────────────────────────────────────────
        var claves = facturas.Select(f => new
        {
            CodigoOriginal = f.CodigoFactura,
            FacturaLimpia  = f.CodigoFactura.Length > 3 ? f.CodigoFactura[3..] : f.CodigoFactura,
            IdSucursal     = f.PrefijoFactura == "FFE" ? 2 : 1
        }).ToList();

        // Obtenemos todas las facturas SQL que coincidan con los números limpios
        var numerosLimpios = claves.Select(c => c.FacturaLimpia).Distinct().ToList();

        // Batch: traer IDs de facturas en SQL Server que ya tienen objeción
        var facturasConObjecionSql = await _sql.ObjecionesDetalle
            .Join(_sql.Facturas,
                  det  => det.IdFactura,
                  fac  => fac.Id,
                  (det, fac) => new { det.IdFactura, fac.NumeroFactura, fac.IdSucursal })
            .Where(x => numerosLimpios.Contains(x.NumeroFactura!))
            .Select(x => new { x.NumeroFactura, x.IdSucursal })
            .Distinct()
            .ToListAsync();

        // Construir hashset para lookup O(1)
        var hashObjeciones = facturasConObjecionSql
            .Select(x => $"{x.NumeroFactura}|{x.IdSucursal}")
            .ToHashSet();

        // Traer también el ValorFactura real de SQL Server (para mostrar el valor contable, no el de la IA)
        var valoresSql = await _sql.Facturas
            .Where(f => numerosLimpios.Contains(f.NumeroFactura!))
            .Select(f => new { f.NumeroFactura, f.IdSucursal, f.ValorFactura })
            .ToListAsync();

        var hashValores = valoresSql.ToDictionary(
            x => $"{x.NumeroFactura}|{x.IdSucursal}",
            x => x.ValorFactura ?? 0
        );

        // ─────────────────────────────────────────────────────────────────────
        // Enriquecer cada factura con el estado real de SQL Server
        // ─────────────────────────────────────────────────────────────────────
        var data = facturas.Select(f =>
        {
            var clave        = claves.First(c => c.CodigoOriginal == f.CodigoFactura);
            var tieneEnSql   = hashObjeciones.Contains($"{clave.FacturaLimpia}|{clave.IdSucursal}");
            var valorSql     = hashValores.TryGetValue($"{clave.FacturaLimpia}|{clave.IdSucursal}", out var vs) ? vs : (decimal?)null;

            return new
            {
                f.Id,
                f.CodigoFactura,
                f.PrefijoFactura,
                f.ValorTotalGlosado,
                // TotalValorFactura: muestra el valor de SQL Server si existe, si no el de la IA
                TotalValorFactura = valorSql ?? f.TotalValorFactura,
                ValorFacturaIA    = f.TotalValorFactura,   // conservamos el de la IA para auditoría
                ValorFacturaSql   = valorSql,              // el contable real
                f.HojaInicio,
                f.HojaFin,
                f.EmpresaObjecion,
                f.CorreoOrigen,
                f.RutaPdf,
                f.IdCorreo,
                f.FechaCreacion,
                EstadoAuditoria  = tieneEnSql ? "Rechazado" : f.EstadoAuditoria,
                TieneObjecionSQL = tieneEnSql
            };
        });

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

