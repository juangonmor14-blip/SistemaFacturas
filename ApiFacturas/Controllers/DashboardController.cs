using Facturas.Core.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ApiFacturas.Services;
using System.Diagnostics;
using System.IO;

namespace ApiFacturas.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class DashboardController : ControllerBase
{
    private readonly PostgresDbContext _pg;
    private readonly SqlServerDbContext _sql;
    private readonly IConfiguration _config;

    public DashboardController(PostgresDbContext pg, SqlServerDbContext sql, IConfiguration config)
    {
        _pg = pg;
        _sql = sql;
        _config = config;
    }

    [HttpGet("stats")]
    public async Task<IActionResult> GetStats()
    {
        var totalFacturas   = await _pg.FacturasGlosa.Select(f => f.CodigoFactura).Distinct().CountAsync();
        var totalGlosas     = await _pg.MotivosGlosa.CountAsync();
        var montoGlosado    = await _pg.FacturasGlosa.SumAsync(f => (decimal?)f.ValorTotalGlosado) ?? 0;
        var montoFacturado  = await _pg.FacturasGlosa.SumAsync(f => (decimal?)f.TotalValorFactura) ?? 0;
        var totalCorreos    = await _pg.FacturasGlosa.Select(f => f.IdCorreo).Distinct().CountAsync();

        return Ok(new
        {
            TotalFacturas   = totalFacturas,
            TotalGlosas     = totalGlosas,
            MontoGlosado    = montoGlosado,
            MontoFacturado  = montoFacturado,
            TotalCorreos    = totalCorreos,
            
            // Métricas de Extracción PDF
            PdfTotal = PdfProcessorService.TotalProcesados,
            PdfNormal = PdfProcessorService.TotalFlujoNormal,
            PdfFallback = PdfProcessorService.TotalFallback
        });
    }

    [HttpGet("health")]
    public IActionResult GetHealth()
    {
        var uptime = DateTime.Now - SystemHealthMonitor.StartTime;
        var ramMb = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024.0);
        
        return Ok(new
        {
            Uptime = $"{uptime.Days}d {uptime.Hours}h {uptime.Minutes}m",
            RamUso = Math.Round(ramMb, 1),
            TotalEx = PdfProcessorService.TotalProcesados,
            AvgSecsIA = Math.Round(SystemHealthMonitor.AverageAiProcessingSeconds, 1),
            FlujoNormal = PdfProcessorService.TotalFlujoNormal,
            FallbackVis = PdfProcessorService.TotalFallback,
            Alerts = SystemHealthMonitor.GetRecentAlerts(),
            // Estadísticas de tokens OpenAI persistentes (desde DB al arrancar)
            TokenStats = new
            {
                InputTokens   = SystemHealthMonitor.TotalInputTokens,
                OutputTokens  = SystemHealthMonitor.TotalOutputTokens,
                TotalTokens   = SystemHealthMonitor.TotalTokens,
                CostoUSD      = Math.Round(SystemHealthMonitor.CostoTotalUSD, 4),
                SaldoInicialUSD  = Math.Round(SystemHealthMonitor.SaldoInicialUSD, 2),
                SaldoRestanteUSD = Math.Round(SystemHealthMonitor.SaldoRestanteUSD, 4),
                PorcentajeUsado  = Math.Round(SystemHealthMonitor.PorcentajeUsado, 2)
            }
        });
    }

    [HttpPost("facturas/{id}/estado")]
    public async Task<IActionResult> UpdateEstadoAuditoria(string id, [FromBody] EstadoUpdateDto dto)
    {
        var factura = await _pg.FacturasGlosa.FirstOrDefaultAsync(f => f.CodigoFactura == id);
        if (factura == null) return NotFound("Factura no encontrada");

        // Si la petición humana declara esto como Glosa o Devolución formal.
        if (dto.Estado == "Rechazado" && !string.IsNullOrEmpty(dto.TipoObjecion))
        {
            // 1. Limpieza de prefijo para buscar en SQL
            string facturaLimpia = factura.CodigoFactura.Length > 3 ? factura.CodigoFactura.Substring(3) : factura.CodigoFactura;
            int idSucursal = factura.CodigoFactura.StartsWith("FFE") ? 2 : 1;

            var sqlFactura = await _sql.Facturas.FirstOrDefaultAsync(f => f.NumeroFactura == facturaLimpia && f.IdSucursal == idSucursal);

            // 2. Validar Existencia
            if (sqlFactura == null)
            {
                return BadRequest($"La factura '{factura.CodigoFactura}' no fue encontrada en la base de datos de historial clínico (SQL Server). No se puede objetar.");
            }

            decimal valorFacturadoSql = sqlFactura.ValorFactura ?? 0;
            decimal valorObjecionReq  = dto.ValorObjecion;

            // 3. Reglas de Negocio Monetarias
            if (dto.TipoObjecion == "GL")
            {
                if (valorObjecionReq >= valorFacturadoSql)
                {
                    return BadRequest($"INCONSISTENCIA GLOSA: El valor glosado ({valorObjecionReq:N2}) NO puede ser mayor o igual al valor facturado en sistema ({valorFacturadoSql:N2}).");
                }
            }
            else if (dto.TipoObjecion == "DV")
            {
                if (valorObjecionReq != valorFacturadoSql)
                {
                    return BadRequest($"INCONSISTENCIA DEVOLUCIÓN: El valor de la devolución ({valorObjecionReq:N2}) DEBE ser exactamente igual al total facturado en sistema ({valorFacturadoSql:N2}).");
                }
            }
            else
            {
                return BadRequest("Tipo de objeción no válido. Permitted: 'GL', 'DV'.");
            }

            // 4. Verificar modo DryRun (pruebas sin afectar producción)
            bool dryRun = _config.GetValue<bool>("Testing:DryRun", false);

            if (dryRun)
            {
                // En modo prueba: validaciones OK pero NO se inserta nada en SQL Server
                return Ok(new
                {
                    Message = "[DRY RUN] Simulación exitosa — NO se guardó nada en la base de datos de producción.",
                    Codigo = factura.CodigoFactura,
                    SimulacionObjecion = new
                    {
                        IdApb = sqlFactura.IdApb,
                        ValorObjecion = valorObjecionReq,
                        TipoObjecion = dto.TipoObjecion,
                        ValorFacturadoSQL = valorFacturadoSql,
                        IdFacturaSQL = sqlFactura.Id,
                        FechaSimulada = DateTime.Now
                    }
                });
            }

            // Get user from claims, default to SistemaJARB_Web if missing for some reason
            var usuCrea = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "SistemaJARB_Web";

            // 4. Persistir Cabecera (T_Objeciones_EF)
            var nuevaObjecion = new Facturas.Core.Models.T_Objeciones_EF
            {
                IdApb = sqlFactura.IdApb,
                Valor_Objecion = valorObjecionReq,
                IdEstado = 22,
                UsuCrea = usuCrea,
                FechaCrea = DateTime.Now,
                Fuac = DateTime.Now,
                FechaObjecion = factura.FechaCreacion, 
                UsuActual = usuCrea
            };

            _sql.Objeciones.Add(nuevaObjecion);
            await _sql.SaveChangesAsync();

            // 5. Persistir Detalle (T_Objeciones_Detalle_EF)
            var detalle = new Facturas.Core.Models.T_Objeciones_Detalle_EF
            {
                IdObjecion = nuevaObjecion.Id,
                IdFactura = sqlFactura.Id,
                Valor_Facturado = valorFacturadoSql,
                Valor_Glosado = valorObjecionReq,
                TipoObjecion = dto.TipoObjecion,
                Valor_Aceptado = 0,
                Valor_Apagar = 0,
                UsuCrea = usuCrea,
                FechaCrea = DateTime.Now
            };

            _sql.ObjecionesDetalle.Add(detalle);
            await _sql.SaveChangesAsync();

            // 6. Sincronizar PDF con servidor de red centralizado (.242)
            if (!dryRun && !string.IsNullOrEmpty(factura.RutaPdf) && System.IO.File.Exists(factura.RutaPdf))
            {
                try
                {
                    await SincronizarSoporteEnRed(nuevaObjecion.Id, factura.RutaPdf, factura.CodigoFactura);
                }
                catch (Exception ex)
                {
                    // No queremos que falle toda la transacción si el recurso de red está inaccesible temporalmente
                    Console.WriteLine($"Error sincronizando PDF en red: {ex.Message}");
                }
            }
        }

        // Siempre marcamos nuestro modelo PostgreSQL para saber que el auditor ya la gestionó
        if (dto.HojaInicio.HasValue) factura.HojaInicio = dto.HojaInicio.Value;
        if (dto.HojaFin.HasValue) factura.HojaFin = dto.HojaFin.Value;
        factura.EstadoAuditoria = dto.Estado;
        await _pg.SaveChangesAsync();

        return Ok(new { Message = "Estado y auditoría actualizados correctamente.", Codigo = factura.CodigoFactura });
    }

    private async Task SincronizarSoporteEnRed(int idObjecion, string rutaLocalPdf, string codigoFactura)
    {
        string usuario = _config["NetworkSettings:User"] ?? "daniel.guevara";
        string password = _config["NetworkSettings:Password"] ?? "Dg12345678";
        string recurso = @"\\192.168.0.242\compartida";
        string destinoBase = $@"{recurso}\SOPORTES\glosas";
        string destinoCompleto = $@"{destinoBase}\OBJECION_{idObjecion}_";
        string archivoDestino = $@"{destinoCompleto}\OBJECION_{idObjecion}_FACTURA_{codigoFactura}.pdf";

        // Desconectar previo si existe
        await RunProcessAsync("net", $@"use {recurso} /delete /y");
        // Conectar
        var res = await RunProcessAsync("net", $@"use {recurso} {password} /user:{usuario}");
        
        if (!Directory.Exists(destinoCompleto))
        {
            Directory.CreateDirectory(destinoCompleto);
        }

        System.IO.File.Copy(rutaLocalPdf, archivoDestino, overwrite: true);
        
        // Opcional: desconectar (lo dejamos montado si hay alto volumen, o desconectamos)
        // await RunProcessAsync("net", $@"use {recurso} /delete /y");
    }

    private Task<int> RunProcessAsync(string filename, string arguments)
    {
        var tcs = new TaskCompletionSource<int>();
        var process = new Process
        {
            StartInfo = {
                FileName = filename,
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false
            },
            EnableRaisingEvents = true
        };

        process.Exited += (sender, args) =>
        {
            tcs.SetResult(process.ExitCode);
            process.Dispose();
        };

        process.Start();
        return tcs.Task;
    }
}

public class EstadoUpdateDto
{
    public string Estado { get; set; } = "Pendiente";
    public string? TipoObjecion { get; set; } // "GL" o "DV"
    public decimal ValorObjecion { get; set; }
    public int? HojaInicio { get; set; }
    public int? HojaFin { get; set; }
}
