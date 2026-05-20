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
    private readonly IHttpClientFactory _httpFactory;

    public DashboardController(PostgresDbContext pg, SqlServerDbContext sql, IConfiguration config, ILogger<DashboardController> logger, IHttpClientFactory httpFactory)
    {
        _pg = pg;
        _sql = sql;
        _config = config;
        _logger = logger;
        _httpFactory = httpFactory;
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

    [HttpGet("test-connection")]
    [AllowAnonymous]
    public IActionResult TestConnection([FromQuery] string? user, [FromQuery] string? pass, [FromQuery] string? path)
    {
        string targetUser = user ?? _config["NetworkSettings:User"] ?? "N/A";
        string targetPass = pass ?? _config["NetworkSettings:Password"] ?? "N/A";
        string targetPath = path ?? @"\\192.168.0.242\compartida";

        try
        {
            ConectarRecursoRed(targetPath, targetUser, targetPass);
            DesconectarRecursoRed(targetPath);
            return Ok(new 
            { 
                Success = true, 
                Message = "Conexión de prueba exitosa", 
                Details = "Conexión establecida correctamente con el servidor de red.",
                Path = targetPath,
                User = targetUser
            });
        }
        catch (Exception ex)
        {
            return BadRequest(new 
            { 
                Success = false, 
                Message = "Fallo de conexión", 
                ErrorType = ex.GetType().Name,
                ErrorMessage = ex.Message
            });
        }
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

            // Tomar el Cod_Funcionario del token de sesión (igual que Python usaba session.id_funcionario)
            var usuCrea = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(usuCrea))
                return Unauthorized("No se pudo identificar el funcionario. Por favor inicia sesión nuevamente.");

            // 4a. IdApb — Replica exacta de consulta_factura_IdApd() del Python:
            //     1° Lee IdApb de T_Factura_EF (ya lo tenemos en sqlFactura.IdApb)
            //     2° Si es 0 o null → busca en Postgres por nombre de aseguradora (id_aseguradora_idapd)
            int idApbFinal = sqlFactura.IdApb;

            if (idApbFinal == 0)
            {
                var configCorreo = await _pg.CorreosGlosas
                    .FirstOrDefaultAsync(c => c.Aseguradora == factura.EmpresaObjecion);

                if (configCorreo?.IdApb != null && configCorreo.IdApb.Value > 0)
                {
                    idApbFinal = configCorreo.IdApb.Value;
                    _logger.LogWarning("IdApb fallback Postgres ({Aseguradora}): {IdApb}", factura.EmpresaObjecion, idApbFinal);
                }
                else
                {
                    return BadRequest($"No se encontró IdApb para la factura {factura.CodigoFactura}. Verifique la configuración del remitente.");
                }
            }
            else
            {
                _logger.LogInformation("IdApb desde T_Factura_EF: {IdApb} (factura {Codigo})", idApbFinal, factura.CodigoFactura);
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

            // 7. Descargar y guardar el PDF recortado (_CG) de forma NATIVA (PdfSharpCore)
            string warningPdfCg = string.Empty;
            if (!dryRun && !string.IsNullOrEmpty(factura.RutaPdf) &&
                dto.HojaInicio.HasValue && dto.HojaFin.HasValue)
            {
                try
                {
                    string recurso     = @"\\192.168.0.242\compartida";
                    string dirObjecion = Path.Combine(recurso, "SOPORTES", "glosas", $"OBJECION_{nuevaObjecion.Id}_");

                    // Autenticar contra la carpeta de red usando las credenciales de appsettings.json
                    string netUser = _config["NetworkSettings:User"] ?? "";
                    string netPass = _config["NetworkSettings:Password"] ?? "";
                    if (!string.IsNullOrEmpty(netUser))
                    {
                        ConectarRecursoRed(recurso, netUser, netPass);
                        _logger.LogInformation("Autenticación de red P/Invoke ejecutada exitosamente para PDF CG: {User}", netUser);
                    }

                    Directory.CreateDirectory(dirObjecion);

                    string archivoCg = Path.Combine(dirObjecion, $"SOPORTE_{nuevaObjecion.Id}_{factura.CodigoFactura}_CG.pdf");
                    
                    // Lógica Nativa .NET para dividir PDF
                    var inPdf = PdfSharpCore.Pdf.IO.PdfReader.Open(factura.RutaPdf, PdfSharpCore.Pdf.IO.PdfDocumentOpenMode.Import);
                    var outPdf = new PdfSharpCore.Pdf.PdfDocument();
                    
                    int inicioIdx = Math.Max(0, dto.HojaInicio.Value - 1);
                    int finIdx = Math.Min(inPdf.PageCount - 1, dto.HojaFin.Value - 1);
                    
                    // En Colombia, el SOPORTE_CG siempre debe llevar la Hoja 1 (Carátula de la factura)
                    // Si la glosa está en páginas posteriores, añadimos la carátula primero.
                    if (inicioIdx > 0 && inPdf.PageCount > 0)
                    {
                        outPdf.AddPage(inPdf.Pages[0]);
                    }
                    
                    // Luego agregamos el rango donde la IA encontró la objeción
                    for (int i = inicioIdx; i <= finIdx; i++)
                    {
                        // Evitamos duplicar la página 1 si ya se agregó
                        if (i == 0 && inicioIdx > 0) continue; 
                        
                        outPdf.AddPage(inPdf.Pages[i]);
                    }
                    
                    outPdf.Save(archivoCg);
                    _logger.LogInformation("PDF CG guardado exitosamente en red: {Ruta}", archivoCg);
                }
                catch (Exception ex)
                {
                    warningPdfCg = $"PDF recortado _CG no se pudo guardar en red: {ex.Message}";
                    _logger.LogWarning(ex, warningPdfCg);
                }
            }

            // 8. Etiquetado de Gmail post-objeción (mantenemos silencioso si falla)
            try
            {
                string gmailServiceUrl = _config["ServicioGmail:Url"] ?? "http://192.168.0.141:8002";
                string? messageId      = factura.IdCorreo;
                string? correoOrigen   = factura.CorreoOrigen;

                if (!string.IsNullOrEmpty(messageId) && !string.IsNullOrEmpty(correoOrigen))
                {
                    var configGmail = await _pg.CorreosGlosas
                        .FirstOrDefaultAsync(c => c.Correo == correoOrigen);

                    string etiqueta    = configGmail?.EtiquetaCorreo ?? "JARB_GLOSADO";
                    string etiquetaEnc = Uri.EscapeDataString(etiqueta);

                    using var gmailClient = _httpFactory.CreateClient();
                    gmailClient.Timeout = TimeSpan.FromSeconds(5);
                    
                    await gmailClient.PostAsync($"{gmailServiceUrl}/gmail/label?message_id={messageId}&label={etiquetaEnc}", null);
                    await gmailClient.PostAsync($"{gmailServiceUrl}/gmail/unlabel?message_id={messageId}&label=INBOX", null);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Etiquetado Gmail no disponible (Servicio Python apagado): {Msg}", ex.Message);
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
                    Gmail   = (string?)null // Suprimimos el texto de UI para mantenerla limpia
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
        string usuario = _config["NetworkSettings:User"] ?? throw new InvalidOperationException("NetworkSettings:User no configurado.");
        string password = _config["NetworkSettings:Password"] ?? throw new InvalidOperationException("NetworkSettings:Password no configurado.");
        string recurso = @"\\192.168.0.242\compartida";
        string dirObjecion = Path.Combine(recurso, "SOPORTES", "glosas", $"OBJECION_{idObjecion}_");
        string archivoDestino = Path.Combine(dirObjecion, $"SOPORTE_{idObjecion}_{codigoFactura}_Completo.pdf");

        // Autenticar contra el recurso de red
        ConectarRecursoRed(recurso, usuario, password);

        Directory.CreateDirectory(dirObjecion);
        System.IO.File.Copy(rutaLocalPdf, archivoDestino, overwrite: true);

        await Task.CompletedTask;
    }

    private async Task<ProcessResult> RunProcessAsync(string filename, string arguments)
    {
        var tcs = new TaskCompletionSource<ProcessResult>();
        var process = new Process
        {
            StartInfo = {
                FileName = filename,
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            },
            EnableRaisingEvents = true
        };

        process.Exited += async (sender, args) =>
        {
            string output = await process.StandardOutput.ReadToEndAsync();
            string error = await process.StandardError.ReadToEndAsync();
            
            if (process.ExitCode != 0)
            {
                _logger.LogError("Proceso {File} falló con código {ExitCode}. Argumentos: {Args}. Salida: {Out}. Error: {Err}", 
                    filename, process.ExitCode, arguments.Replace(_config["NetworkSettings:Password"] ?? "---", "******"), output, error);
            }
            else
            {
                _logger.LogInformation("Proceso {File} ejecutado con éxito. Salida: {Out}", filename, output);
            }
            
            tcs.SetResult(new ProcessResult { ExitCode = process.ExitCode, Output = output, Error = error });
            process.Dispose();
        };

        process.Start();
        return await tcs.Task;
    }

    [System.Runtime.InteropServices.DllImport("mpr.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int WNetAddConnection2(NetResource netResource, string password, string username, int flags);

    [System.Runtime.InteropServices.DllImport("mpr.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int WNetCancelConnection2(string name, int flags, bool force);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private class NetResource
    {
        public int Scope;
        public int ResourceType;
        public int DisplayType;
        public int Usage;
        public string? LocalName;
        public string? RemoteName;
        public string? Comment;
        public string? Provider;
    }

    private void ConectarRecursoRed(string remoteName, string username, string password)
    {
        var netResource = new NetResource
        {
            Scope = 2, // ResourceScope.GlobalNetwork
            ResourceType = 1, // ResourceType.Disk
            DisplayType = 3, // ResourceDisplaytype.Share
            Usage = 1, // ResourceUsage.Connectable
            RemoteName = remoteName
        };

        // Cancelar conexiones anteriores activas para este recurso para evitar conflictos de múltiples credenciales
        WNetCancelConnection2(remoteName, 0, true);

        int result = WNetAddConnection2(netResource, password, username, 0);
        if (result != 0)
        {
            throw new System.ComponentModel.Win32Exception(result, $"Fallo WNetAddConnection2 ({result})");
        }
    }

    private void DesconectarRecursoRed(string remoteName)
    {
        WNetCancelConnection2(remoteName, 0, true);
    }
}

public class ProcessResult
{
    public int ExitCode { get; set; }
    public string Output { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;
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
