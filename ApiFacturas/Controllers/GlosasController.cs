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

    // GET api/glosas?page=1&pageSize=20&search=FEL...&estado=...&fecha=...
    [HttpGet]
    public async Task<IActionResult> GetFacturas(
        [FromQuery] int page = 1, 
        [FromQuery] int pageSize = 20, 
        [FromQuery] string? search = null,
        [FromQuery] string? estado = null,
        [FromQuery] string? fecha = null)
    {
        var query = _pg.FacturasGlosa.AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(f => f.CodigoFactura.Contains(search) || f.EmpresaObjecion!.Contains(search));

        if (!string.IsNullOrWhiteSpace(estado))
        {
            if (estado == "Pendiente")
            {
                query = query.Where(f => f.EstadoAuditoria == "Pendiente");
            }
            else if (estado == "ObjecionCreada")
            {
                query = query.Where(f => f.EstadoAuditoria == "Rechazado" || f.EstadoAuditoria == "Aprobado");
            }
            else if (estado == "Limpia")
            {
                query = query.Where(f => f.EstadoAuditoria == "Pendiente" && f.ValorTotalGlosado == 0);
            }
        }

        if (!string.IsNullOrWhiteSpace(fecha) && DateTime.TryParse(fecha, out var parsedDate))
        {
            var dateOnly = parsedDate.Date;
            var nextDay = dateOnly.AddDays(1);
            query = query.Where(f => f.FechaCreacion >= dateOnly && f.FechaCreacion < nextDay);
        }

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

        // 1. Filtrar primero las facturas de interés en SQL Server para obtener sus Ids
        var sqlFacturas = await _sql.Facturas
            .Where(f => numerosLimpios.Contains(f.NumeroFactura!))
            .Select(f => new { f.Id, f.NumeroFactura, f.IdSucursal, f.ValorFactura })
            .ToListAsync();

        var sqlFacturasIds = sqlFacturas.Select(sf => sf.Id).ToList();

        // 2. Traer las objeciones asociadas a esas facturas filtradas
        var detallesHistorial = await _sql.ObjecionesDetalle
            .Where(det => sqlFacturasIds.Contains(det.IdFactura))
            .Join(_sql.Objeciones,
                  det => det.IdObjecion,
                  obj => obj.Id,
                  (det, obj) => new
                  {
                      det.IdFactura,
                      det.Valor_Glosado,
                      det.TipoObjecion,
                      obj.FechaCrea,
                      obj.UsuCrea
                  })
            .ToListAsync();

        // Mapear los detallesHistorial al formato requerido, cruzando con sqlFacturas
        var objecionesHistorial = detallesHistorial.Select(d =>
        {
            var fac = sqlFacturas.First(sf => sf.Id == d.IdFactura);
            return new
            {
                NumeroFactura = fac.NumeroFactura,
                IdSucursal = fac.IdSucursal,
                Valor_Glosado = d.Valor_Glosado,
                TipoObjecion = d.TipoObjecion,
                FechaCrea = d.FechaCrea,
                UsuCrea = d.UsuCrea
            };
        }).ToList();

        // Agrupar por factura y tomar la objeción más reciente de cada una
        var hashObjeciones = objecionesHistorial
            .GroupBy(x => $"{x.NumeroFactura}|{x.IdSucursal}")
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.FechaCrea).First()
            );

        var hashValores = sqlFacturas.ToDictionary(
            x => $"{x.NumeroFactura}|{x.IdSucursal}",
            x => x.ValorFactura ?? 0
        );

        // ─────────────────────────────────────────────────────────────────────
        // Enriquecer cada factura con el historial real de SQL Server
        // ─────────────────────────────────────────────────────────────────────
        var data = facturas.Select(f =>
        {
            var clave    = claves.First(c => c.CodigoOriginal == f.CodigoFactura);
            var sqlKey   = $"{clave.FacturaLimpia}|{clave.IdSucursal}";
            var historial = hashObjeciones.TryGetValue(sqlKey, out var h) ? h : null;
            var tieneEnSql = historial != null;
            var valorSql = hashValores.TryGetValue(sqlKey, out var vs) ? vs : (decimal?)null;

            // Determinar origen de la objeción:
            // "Sistema"    → la objeción existe en SQL Y en Postgres está como "Rechazado" (creada por este app)
            // "Preexistente" → la objeción existe en SQL pero en Postgres sigue "Pendiente" (creada manualmente en ERP)
            // "Pendiente"  → sin objeción en SQL Server
            string origenObjecion = tieneEnSql
                ? (f.EstadoAuditoria == "Rechazado" ? "Sistema" : "Preexistente")
                : "Pendiente";

            return new
            {
                f.Id,
                f.CodigoFactura,
                f.PrefijoFactura,
                f.ValorTotalGlosado,
                TotalValorFactura = valorSql ?? f.TotalValorFactura,
                ValorFacturaIA    = f.TotalValorFactura,
                ValorFacturaSql   = valorSql,
                f.HojaInicio,
                f.HojaFin,
                f.EmpresaObjecion,
                f.CorreoOrigen,
                f.RutaPdf,
                f.IdCorreo,
                f.FechaCreacion,
                EstadoAuditoria  = tieneEnSql ? "Rechazado" : f.EstadoAuditoria,
                TieneObjecionSQL = tieneEnSql,
                OrigenObjecion   = origenObjecion,
                // Datos de la objeción histórica del ERP (para mostrar "creada antes")
                ObjecionHistorial = historial == null ? null : new
                {
                    FechaCreacion = historial.FechaCrea,
                    ValorGlosado  = historial.Valor_Glosado,
                    TipoObjecion  = historial.TipoObjecion,
                    UsuarioCrea   = historial.UsuCrea
                }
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

