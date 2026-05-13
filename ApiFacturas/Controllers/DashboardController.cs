using Facturas.Core.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ApiFacturas.Services;
using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace ApiFacturas.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class DashboardController : ControllerBase
{
    private readonly PostgresDbContext _pg;
    private readonly SqlServerDbContext _sql;
    private readonly IConfiguration _config;
    private readonly ILogger<DashboardController> _logger;

    public DashboardController(PostgresDbContext pg, SqlServerDbContext sql, IConfiguration config, ILogger<DashboardController> logger)
    {
        _pg = pg;
        _sql = sql;
        _config = config;
        _logger = logger;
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

            // 2b. Aviso de valor diferente entre correo y SQL Server (como hacía el Python)
            decimal valorCorreo = factura.TotalValorFactura;
            if (valorCorreo != valorFacturadoSql && dto.ForzarValorDiferente != true)
            {
                return StatusCode(409, new
                {
                    Message = $"ADVERTENCIA: El valor de la factura del correo ({valorCorreo:N2}) es diferente al registrado en el sistema ({valorFacturadoSql:N2}).",
                    ValorCorreo = valorCorreo,
                    ValorSistema = valorFacturadoSql,
                    Diferencia = Math.Abs(valorCorreo - valorFacturadoSql),
                    AccionRequerida = "Si desea continuar de todas formas, confirme en el modal."
                });
            }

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

            // 4a. Fallback IdApb: Si SQL Server no tiene IdApb, buscar en PostgreSQL por aseguradora
            int idApbFinal = sqlFactura.IdApb;
            if (idApbFinal == 0)
            {
                var correoConfig = await _pg.CorreosGlosas
                    .FirstOrDefaultAsync(c => c.Aseguradora == factura.EmpresaObjecion);
                if (correoConfig?.IdApb != null && correoConfig.IdApb.Value > 0)
                {
                    idApbFinal = correoConfig.IdApb.Value;
                    _logger.LogWarning("IdApb fallback: Usando IdApb={IdApb} de PostgreSQL para factura {Codigo}", idApbFinal, factura.CodigoFactura);
                }
                else
                {
                    return BadRequest($"No se encontró el IdApb para la factura {factura.CodigoFactura} ni en SQL Server ni en PostgreSQL. Contacte al área de sistemas.");
                }
            }

            // 4b. Persistir Cabecera (T_Objeciones_EF)
            var nuevaObjecion = new Facturas.Core.Models.T_Objeciones_EF
            {
                IdApb = idApbFinal,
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

            // 5b. Log de auditoría con Serilog (equivalente a _guardar_log_objecion del Python)
            _logger.LogInformation(
                "OBJECION CREADA | IdGlosas={IdGlosas} | IdDetalle={IdDetalle} | Factura={Codigo} | Tipo={Tipo} | ValorObjecion={Valor} | ValorFacturadoSQL={ValorSQL} | Usuario={Usuario}",
                nuevaObjecion.Id, detalle.Id, factura.CodigoFactura, dto.TipoObjecion, valorObjecionReq, valorFacturadoSql, usuCrea);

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

            // 7. Descargar y guardar el PDF recortado (_CG) desde el servicio de PDFs (puerto 8001)
            //    Equivalente al SOPORTE_{IdGlosas}_{codigo}_CG.pdf del AppCategorizador Python
            string warningPdfCg = string.Empty;
            if (!dryRun && !string.IsNullOrEmpty(factura.RutaPdf) &&
                dto.HojaInicio.HasValue && dto.HojaFin.HasValue)
            {
                try
                {
                    string pdfServiceUrl  = _config["ServicioPdf:Url"] ?? "http://192.168.0.141:8001";
                    // Normalizar la ruta relativa del PDF para el servicio
                    string rutaRelativa = factura.RutaPdf
                        .Replace("\\\\", "/")
                        .Replace("\\", "/");
                    // Quitar prefijo local si existe
                    int idxFacturas = rutaRelativa.IndexOf("facturas/", StringComparison.OrdinalIgnoreCase);
                    if (idxFacturas >= 0) rutaRelativa = rutaRelativa[idxFacturas..];

                    string urlCg = $"{pdfServiceUrl}/pdf/{rutaRelativa}?pagina_inicio={dto.HojaInicio.Value}&pagina_fin={dto.HojaFin.Value}";

                    using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                    var pdfBytes = await httpClient.GetByteArrayAsync(urlCg);

                    // Guardar en la carpeta de soportes de red (misma raíz que el completo)
                    // El recurso de red ya fue montado por SincronizarSoporteEnRed en el paso 6
                    string recurso  = @"\\192.168.0.242\compartida";
                    string destinoCg = $@"{recurso}\SOPORTES\glosas\OBJECION_{nuevaObjecion.Id}_";
                    if (!Directory.Exists(destinoCg)) Directory.CreateDirectory(destinoCg);

                    string archivoCg = $@"{destinoCg}\SOPORTE_{nuevaObjecion.Id}_{factura.CodigoFactura}_CG.pdf";
                    await System.IO.File.WriteAllBytesAsync(archivoCg, pdfBytes);
                }
                catch (Exception ex)
                {
                    warningPdfCg = $"PDF recortado _CG no se pudo guardar: {ex.Message}";
                    Console.WriteLine($"[WARN] {warningPdfCg}");
                }
            }

            // 8. Etiquetado de Gmail post-objeción (equivalente al lavel_correo del Python)
            //    factura.IdCorreo  = message_id de Gmail (ej: "18f3b2c1...")
            //    factura.CorreoOrigen = dirección del remitente (ej: "empresa@eps.com")
            //    La etiqueta a aplicar se busca en la tabla correosglosas por correo de origen
            string warningGmail = string.Empty;
            try
            {
                string gmailServiceUrl = _config["ServicioGmail:Url"] ?? "http://192.168.0.141:8002";
                string? messageId      = factura.IdCorreo;    // message_id directo de Gmail
                string? correoOrigen   = factura.CorreoOrigen;

                if (!string.IsNullOrEmpty(messageId) && !string.IsNullOrEmpty(correoOrigen))
                {
                    // Buscar la etiqueta configurada para este correo remitente
                    var configCorreo = await _pg.CorreosGlosas
                        .FirstOrDefaultAsync(c => c.Correo == correoOrigen);

                    string etiqueta    = configCorreo?.EtiquetaCorreo ?? "JARB_GLOSADO";
                    string etiquetaEnc = Uri.EscapeDataString(etiqueta);

                    using var gmailClient = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

                    // Aplicar la etiqueta de la glosa al mensaje
                    var respLabel = await gmailClient.PostAsync(
                        $"{gmailServiceUrl}/gmail/label?message_id={messageId}&label={etiquetaEnc}",
                        null);

                    // Quitar de INBOX (como lo hacía el Python)
                    var respUnlabel = await gmailClient.PostAsync(
                        $"{gmailServiceUrl}/gmail/unlabel?message_id={messageId}&label=INBOX",
                        null);

                    if (!respLabel.IsSuccessStatusCode || !respUnlabel.IsSuccessStatusCode)
                        warningGmail = $"Gmail parcialmente etiquetado (label:{respLabel.StatusCode}, unlabel:{respUnlabel.StatusCode})";
                }
                else
                {
                    warningGmail = "Sin message_id o correo de origen; etiquetado Gmail omitido.";
                }
            }
            catch (Exception ex)
            {
                // El etiquetado NO revierte la objeción (igual que en Python)
                warningGmail = $"Etiquetado Gmail no disponible: {ex.Message}";
                Console.WriteLine($"[WARN] {warningGmail}");
            }

            // Marcar en PostgreSQL con los IDs generados
            factura.EstadoAuditoria = dto.Estado;
            if (dto.HojaInicio.HasValue) factura.HojaInicio = dto.HojaInicio.Value;
            if (dto.HojaFin.HasValue)    factura.HojaFin    = dto.HojaFin.Value;
            await _pg.SaveChangesAsync();

            return Ok(new
            {
                Message     = "Objeción creada correctamente en SQL Server.",
                Codigo      = factura.CodigoFactura,
                IdGlosas    = nuevaObjecion.Id,
                IdDetalle   = detalle.Id,
                TipoObjecion = dto.TipoObjecion,
                ValorObjecion = valorObjecionReq,
                ValorFacturadoSQL = valorFacturadoSql,
                Warnings    = new
                {
                    PdfCg   = warningPdfCg.Length > 0 ? warningPdfCg : null,
                    Gmail   = warningGmail.Length  > 0 ? warningGmail  : null
                }
            });
        }

        // Para estados que no son Rechazado/Objeción formal (ej. Aprobado, Revisión)
        if (dto.HojaInicio.HasValue) factura.HojaInicio = dto.HojaInicio.Value;
        if (dto.HojaFin.HasValue)    factura.HojaFin    = dto.HojaFin.Value;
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
        string archivoDestino = $@"{destinoCompleto}\SOPORTE_{idObjecion}_{codigoFactura}_Completo.pdf";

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
    /// <summary>Prefijo de la factura (ej: "FFE"). Se usa para determinar id_sucursal.</summary>
    public string? Prefijo { get; set; }
    /// <summary>Si true, continúa aunque el valor del correo difiera del de SQL Server.</summary>
    public bool? ForzarValorDiferente { get; set; }
}
