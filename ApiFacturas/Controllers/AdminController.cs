using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Facturas.Core.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using System.Text.RegularExpressions;

namespace ApiFacturas.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize] // Solo usuarios autenticados pueden acceder
public class AdminController : ControllerBase
{
    private readonly PostgresDbContext _pg;
    private readonly SqlServerDbContext _sql;
    private readonly IConfiguration _config;

    public AdminController(PostgresDbContext pg, SqlServerDbContext sql, IConfiguration config)
    {
        _pg = pg;
        _sql = sql;
        _config = config;
    }

    /// <summary>
    /// Dashboard completo de administración — costos, operación y rendimiento.
    /// GET /api/admin/dashboard?dias=30
    /// </summary>
    [HttpGet("dashboard")]
    public async Task<IActionResult> GetDashboard([FromQuery] int dias = 30)
    {
        var desde = DateTime.UtcNow.AddDays(-dias);

        // ── 1. SECCIÓN DE COSTOS ────────────────────────────────────────────
        var costoRows = await _pg.AuditCostos
            .Where(a => a.FechaOperacion >= desde)
            .ToListAsync();

        var costoTotalUsd    = costoRows.Sum(r => r.CostoUsd);
        var diasTranscurridos = Math.Max(1, (DateTime.UtcNow - desde).TotalDays);
        var proyeccionMesUsd  = (double)costoTotalUsd / diasTranscurridos * 30;

        // Saldo configurado en appsettings
        var saldoInicialUsd = _config.GetValue<decimal>("OpenAISettings:SaldoInicialUSD", 0);
        var saldoRestanteUsd = saldoInicialUsd - costoTotalUsd;

        // Gasto agrupado por día (para gráfico de línea)
        var gastoPorDia = costoRows
            .GroupBy(r => r.FechaOperacion.ToLocalTime().Date)
            .OrderBy(g => g.Key)
            .Select(g => new
            {
                fecha  = g.Key.ToString("yyyy-MM-dd"),
                usd    = g.Sum(r => r.CostoUsd),
                ops    = g.Count()
            })
            .ToList();

        // Top modelos por costo
        var porModelo = costoRows
            .GroupBy(r => r.ModeloIa)
            .Select(g => new { modelo = g.Key, usd = g.Sum(r => r.CostoUsd), ops = g.Count() })
            .OrderByDescending(x => x.usd)
            .ToList();

        // Top 10 facturas más costosas
        var topFacturas = costoRows
            .Where(r => !string.IsNullOrEmpty(r.CodigoFactura))
            .OrderByDescending(r => r.CostoUsd)
            .Take(10)
            .Select(r => new { r.CodigoFactura, r.CostoUsd, r.TokensTotal, r.TiempoEjecucionMs })
            .ToList();

        // ── 2. SECCIÓN DE OPERACIÓN ──────────────────────────────────────────
        var hoy = DateTime.UtcNow.Date;

        var totalHoy      = costoRows.Count(r => r.FechaOperacion.ToLocalTime().Date == hoy);
        var exitososHoy   = costoRows.Count(r => r.FechaOperacion.ToLocalTime().Date == hoy && r.Resultado == "Exitoso");
        var fallidosHoy   = costoRows.Count(r => r.FechaOperacion.ToLocalTime().Date == hoy && r.Resultado == "Fallo");
        var tasaExito     = totalHoy > 0 ? Math.Round((double)exitososHoy / totalHoy * 100, 1) : 0.0;

        // Estadísticas de facturas del período
        var facturasPeriodo = await _pg.FacturasGlosa
            .Where(f => f.FechaCreacion >= desde)
            .ToListAsync();

        var totalPendientes    = facturasPeriodo.Count(f => f.EstadoAuditoria == "Pendiente");
        var totalAprobadas     = facturasPeriodo.Count(f => f.EstadoAuditoria == "Aprobado" || f.EstadoAuditoria == "Rechazado");
        var totalGlosadoCop    = facturasPeriodo.Sum(f => f.ValorTotalGlosado);

        // Facturas por EPS (top 8)
        var porEps = facturasPeriodo
            .Where(f => !string.IsNullOrEmpty(f.EmpresaObjecion))
            .GroupBy(f => f.EmpresaObjecion!)
            .Select(g => new { eps = g.Key, total = g.Count(), valorCop = g.Sum(x => x.ValorTotalGlosado) })
            .OrderByDescending(x => x.total)
            .Take(8)
            .ToList();

        // Actividad por hora (últimas 24h)
        var hace24h = DateTime.UtcNow.AddHours(-24);
        var actividadPorHora = costoRows
            .Where(r => r.FechaOperacion >= hace24h)
            .GroupBy(r => r.FechaOperacion.ToLocalTime().Hour)
            .Select(g => new { hora = g.Key, ops = g.Count() })
            .OrderBy(x => x.hora)
            .ToList();

        // ── 3. SECCIÓN DE RENDIMIENTO ────────────────────────────────────────
        var workerCiclos = await _pg.AuditRendimientoWorker
            .Where(w => w.FechaInicio >= desde)
            .OrderByDescending(w => w.FechaInicio)
            .ToListAsync();

        var ciclosHoy          = workerCiclos.Count(w => w.FechaInicio.ToLocalTime().Date == hoy);
        var tiempoPromedioMs   = costoRows.Any() ? (int)costoRows.Average(r => r.TiempoEjecucionMs) : 0;
        var tiempoMaxMs        = costoRows.Any() ? costoRows.Max(r => r.TiempoEjecucionMs) : 0;
        var tokensPromedioPdf  = costoRows.Any() ? (int)costoRows.Where(r => r.TokensTotal > 0).DefaultIfEmpty().Average(r => r?.TokensTotal ?? 0) : 0;
        var ramPromedio        = workerCiclos.Any() ? Math.Round((double)workerCiclos.Average(w => w.MemoriaMbFin), 1) : 0.0;

        // Tendencia tokens 30 días
        var tendenciaTokens = costoRows
            .GroupBy(r => r.FechaOperacion.ToLocalTime().Date)
            .OrderBy(g => g.Key)
            .Select(g => new
            {
                fecha  = g.Key.ToString("yyyy-MM-dd"),
                tokens = g.Sum(r => r.TokensTotal),
                usd    = g.Sum(r => r.CostoUsd)
            })
            .ToList();

        // Últimos 10 ciclos del worker
        var ultimosCiclos = workerCiclos
            .Take(10)
            .Select(w => new
            {
                fecha       = w.FechaInicio.ToLocalTime().ToString("MM/dd HH:mm"),
                encontrados = w.CorreosEncontrados,
                procesados  = w.CorreosProcesados,
                fallidos    = w.CorreosFallidos,
                duracionMs  = w.DuracionTotalMs,
                ramMb       = w.MemoriaMbFin
            })
            .ToList();

        // ── RESPUESTA ────────────────────────────────────────────────────────
        return Ok(new
        {
            periodo = new { dias, desde = desde.ToString("yyyy-MM-dd"), hasta = DateTime.UtcNow.ToString("yyyy-MM-dd") },

            costos = new
            {
                totalUsd          = Math.Round(costoTotalUsd, 4),
                proyeccionMesUsd  = Math.Round((decimal)proyeccionMesUsd, 4),
                saldoInicialUsd,
                saldoRestanteUsd  = Math.Round(saldoRestanteUsd, 4),
                porcentajeConsumo = saldoInicialUsd > 0
                    ? Math.Round((double)(costoTotalUsd / saldoInicialUsd * 100), 1)
                    : 0.0,
                totalOperaciones  = costoRows.Count,
                gastoPorDia,
                porModelo,
                topFacturas
            },

            operacion = new
            {
                totalHoy,
                exitososHoy,
                fallidosHoy,
                tasaExitoPct       = tasaExito,
                facturasPendientes = totalPendientes,
                facturasAprobadas  = totalAprobadas,
                totalGlosadoCop,
                porEps,
                actividadPorHora
            },

            rendimiento = new
            {
                tiempoPromedioMs,
                tiempoMaxMs,
                tokensPromedioPdf,
                ramPromedioMb      = ramPromedio,
                ciclosHoy,
                totalCiclosPeriodo = workerCiclos.Count,
                tendenciaTokens,
                ultimosCiclos
            }
        });
    }

    [HttpGet("clean-invoices-report")]
    public async Task<IActionResult> GetCleanInvoicesReport()
    {
        var facturasLimpias = await _pg.FacturasGlosa
            .Where(f => f.ValorTotalGlosado == 0)
            .OrderByDescending(f => f.FechaCreacion)
            .ToListAsync();

        // ─────────────────────────────────────────────────────────────────────
        // CONSULTA MASIVA A SQL SERVER — obtener objeciones reales
        // ─────────────────────────────────────────────────────────────────────
        var claves = facturasLimpias.Select(f => new
        {
            CodigoOriginal = f.CodigoFactura,
            FacturaLimpia  = f.CodigoFactura.Length > 3 ? f.CodigoFactura[3..] : f.CodigoFactura,
            IdSucursal     = f.PrefijoFactura == "FFE" ? 2 : 1
        }).ToList();

        var numerosLimpios = claves.Select(c => c.FacturaLimpia).Distinct().ToList();

        // Obtener facturas de SQL Server
        var sqlFacturas = await _sql.Facturas
            .Where(f => numerosLimpios.Contains(f.NumeroFactura!))
            .Select(f => new { f.Id, f.NumeroFactura, f.IdSucursal, f.ValorFactura })
            .ToListAsync();

        var sqlFacturasIds = sqlFacturas.Select(sf => sf.Id).ToList();

        // Obtener objeciones asociadas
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

        var hashObjeciones = objecionesHistorial
            .GroupBy(x => $"{x.NumeroFactura}|{x.IdSucursal}")
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.FechaCrea).First()
            );

        var report = new List<object>();

        foreach (var fac in facturasLimpias)
        {
            if (string.IsNullOrEmpty(fac.RutaPdf) || !System.IO.File.Exists(fac.RutaPdf))
            {
                continue;
            }

            // Calcular origen de objeción preexistente/sistema para esta factura
            var c = claves.First(cl => cl.CodigoOriginal == fac.CodigoFactura);
            var sqlKey = $"{c.FacturaLimpia}|{c.IdSucursal}";
            var historial = hashObjeciones.TryGetValue(sqlKey, out var h) ? h : null;
            var tieneEnSql = historial != null;

            string origenObjecion = tieneEnSql
                ? (fac.EstadoAuditoria == "Rechazado" ? "Sistema" : "Preexistente")
                : "Pendiente";

            try
            {
                using var document = PdfDocument.Open(fac.RutaPdf);
                int pageNum = 1;
                foreach (var page in document.GetPages())
                {
                    var pageText = ContentOrderTextExtractor.GetText(page);
                    if (string.IsNullOrWhiteSpace(pageText))
                    {
                        pageNum++;
                        continue;
                    }

                    // 1. Validar que la página pertenezca a esta factura específica
                    var cleanNum = fac.CodigoFactura.Length > 3 ? fac.CodigoFactura[3..] : fac.CodigoFactura;
                    bool containsInvoiceNumber = pageText.Contains(fac.CodigoFactura, StringComparison.OrdinalIgnoreCase) 
                                                 || pageText.Contains(cleanNum, StringComparison.OrdinalIgnoreCase);

                    if (!containsInvoiceNumber)
                    {
                        pageNum++;
                        continue;
                    }

                    // 2. Comprobar si la página es sospechosa de glosa real
                    if (IsSuspiciousPage(pageText, out string reason, out string matchedKeyword))
                    {
                        report.Add(new
                        {
                            codigoFactura = fac.CodigoFactura,
                            rutaPdf = fac.RutaPdf,
                            fechaProcesamiento = fac.FechaCreacion.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                            idCorreo = fac.IdCorreo,
                            correoOrigen = fac.CorreoOrigen,
                            paginasPdf = document.NumberOfPages,
                            motivoSospecha = reason,
                            vistaPreviaContexto = ExtractContext(pageText, matchedKeyword),
                            empresaObjecion = fac.EmpresaObjecion,
                            totalValorFactura = fac.TotalValorFactura,
                            valorTotalGlosado = fac.ValorTotalGlosado,
                            estadoAuditoria = fac.EstadoAuditoria,
                            valorFacturaSql = fac.TotalValorFactura,
                            
                            // Nuevos campos para Bug 1 y Mejora 2
                            paginaHallazgo = pageNum,
                            origenObjecion = origenObjecion,
                            objecionHistorial = historial == null ? null : new
                            {
                                fechaCreacion = historial.FechaCrea,
                                valorGlosado = historial.Valor_Glosado,
                                tipoObjecion = historial.TipoObjecion,
                                usuarioCrea = historial.UsuCrea
                            }
                        });
                        break;
                    }
                    pageNum++;
                }
            }
            catch (Exception)
            {
                // Ignorar error de PDF específico
            }
        }

        return Ok(new
        {
            totalAnalizadas = facturasLimpias.Count,
            totalSospechosas = report.Count,
            facturasSospechosas = report
        });
    }

    /// <summary>
    /// CORRECCIÓN MASIVA AUTOMÁTICA — Escanea los PDFs de todas las facturas con
    /// ValorTotalGlosado == 0 y extrae el "Valor Objetado" real del resumen del documento.
    /// Si el valor extraído es > 0, actualiza la BD directamente.
    /// POST /api/admin/bulk-fix-clean-invoices
    /// </summary>
    [HttpPost("bulk-fix-clean-invoices")]
    public async Task<IActionResult> BulkFixCleanInvoices()
    {
        // Buscar todas las facturas en estado "Pendiente" para poder recalcular y corregir
        // tanto las de $0 como las que quedaron con valores duplicados erróneos por el cruce anterior.
        var candidatas = await _pg.FacturasGlosa
            .Where(f => f.EstadoAuditoria == "Pendiente")
            .OrderByDescending(f => f.FechaCreacion)
            .ToListAsync();

        var adjuntosBase = _config["PdfSettings:AdjuntosPath"] ?? @"D:\Adjuntos";

        var corregidas   = new List<object>();
        var sinPdf       = new List<string>();
        var yaLimpias    = new List<string>();
        var errores      = new List<string>();

        // Regex flexibles para capturar los valores al pie de la liquidación (con calificadores opcionales)
        var regexObjetado = new Regex(
            @"(?:Valor\s+Objetado|Valor\s+Glosado|Vlr\.?\s*Objetado|Vlr\.?\s*Glosa|Total\s+Objetado|Total\s+Glosa|Valor\s+de\s+Objeci[oó]n|Valor\s+Glosa)(?:\s+(?:Anterior|Actual|Inicial|Acumulado|Total))?\s*[:]\s*\$?\s*([\d.,]+)",
            RegexOptions.IgnoreCase);

        var regexReclamacion = new Regex(
            @"Valor\s+de\s+Reclamaci[oó]n\s*[:]\s*\$?\s*([\d.,]+)",
            RegexOptions.IgnoreCase);

        var regexPagado = new Regex(
            @"Valor\s+Pagado(?:\s+(?:Acumulado|Actual))?\s*[:]\s*\$?\s*([\d.,]+)",
            RegexOptions.IgnoreCase);

        foreach (var fac in candidatas)
        {
            if (string.IsNullOrEmpty(fac.RutaPdf) || !System.IO.File.Exists(fac.RutaPdf))
            {
                sinPdf.Add(fac.CodigoFactura);
                continue;
            }

            try
            {
                // Cargar todo el texto del PDF ordenadamente por páginas
                var allPageTexts = new List<string>();
                using (var doc = PdfDocument.Open(fac.RutaPdf))
                {
                    foreach (var page in doc.GetPages())
                        allPageTexts.Add(ContentOrderTextExtractor.GetText(page));
                }

                string fullPdfText = string.Join("\n", allPageTexts);

                // ── DELIMITACIÓN CRÍTICA POR BLOQUES DE LIQUIDACIÓN ──────────────────
                var regexInicioLiq = new Regex(@"Liquidaci[oó]n\s+de\s+siniestro", RegexOptions.IgnoreCase);
                var matchesInicio = regexInicioLiq.Matches(fullPdfText);

                var bloques = new List<(int start, int end, string text)>();
                if (matchesInicio.Count > 0)
                {
                    for (int i = 0; i < matchesInicio.Count; i++)
                    {
                        int start = matchesInicio[i].Index;
                        int end = (i + 1 < matchesInicio.Count) ? matchesInicio[i + 1].Index : fullPdfText.Length;
                        bloques.Add((start, end, fullPdfText.Substring(start, end - start)));
                    }
                }
                else
                {
                    bloques.Add((0, fullPdfText.Length, fullPdfText));
                }

                // Buscar el bloque que contiene la liquidación de la factura actual
                string delimitedText = string.Empty;
                for (int i = 0; i < bloques.Count; i++)
                {
                    var txt = bloques[i].text;
                    if (txt.Contains(fac.CodigoFactura, StringComparison.OrdinalIgnoreCase))
                    {
                        // La liquidación real de siniestro tiene asociada la palabra "Víctima"
                        if (Regex.IsMatch(txt, @"V[ií]ctima\s*:", RegexOptions.IgnoreCase))
                        {
                            delimitedText = txt;
                            break;
                        }
                    }
                }

                // Fallback 1: Buscar por mayor longitud si no coincidió el filtro de Víctima
                if (string.IsNullOrEmpty(delimitedText))
                {
                    var candidato = bloques
                        .Where(b => b.text.Contains(fac.CodigoFactura, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(b => b.text.Length)
                        .FirstOrDefault();

                    if (candidato.text != null)
                    {
                        delimitedText = candidato.text;
                    }
                }

                // Fallback final: PDF completo
                if (string.IsNullOrEmpty(delimitedText))
                {
                    delimitedText = fullPdfText;
                }

                // ── EXTRACCIÓN DE VALORES ──────────────────────────────────────────
                decimal valorObjetado = 0;
                string fuente = "Confirmada $0";

                // Estrategia 1: Match Directo
                var matchesObjetado = regexObjetado.Matches(delimitedText);
                if (matchesObjetado.Count > 0)
                {
                    // Priorizar el valor de la liquidación "Actual"
                    var matchActual = matchesObjetado.Cast<Match>().FirstOrDefault(x => x.Value.Contains("Actual", StringComparison.OrdinalIgnoreCase));
                    if (matchActual != null)
                    {
                        valorObjetado = ParsePesoValue(matchActual.Groups[1].Value);
                        fuente = "Valor Objetado Actual en PDF";
                    }
                    else
                    {
                        valorObjetado = ParsePesoValue(matchesObjetado[0].Groups[1].Value);
                        fuente = "Valor Objetado en PDF";
                    }
                }

                // Estrategia 2: Resta Reclamación - Pagado
                if (valorObjetado == 0)
                {
                    var mRec = regexReclamacion.Match(delimitedText);
                    var matchesPagado = regexPagado.Matches(delimitedText);

                    if (mRec.Success && matchesPagado.Count > 0)
                    {
                        var recl = ParsePesoValue(mRec.Groups[1].Value);
                        
                        // Priorizar el valor pagado "Acumulado" para la resta
                        var matchAcumulado = matchesPagado.Cast<Match>().FirstOrDefault(x => x.Value.Contains("Acumulado", StringComparison.OrdinalIgnoreCase));
                        decimal pag = 0;
                        if (matchAcumulado != null)
                        {
                            pag = ParsePesoValue(matchAcumulado.Groups[1].Value);
                        }
                        else
                        {
                            pag = ParsePesoValue(matchesPagado[0].Groups[1].Value);
                        }

                        if (recl > pag && recl - pag >= 500)
                        {
                            valorObjetado = recl - pag;
                            fuente = "Diferencia Reclamación-Pagado";
                        }
                    }
                }

                // Si se recalculó un valor diferente, actualizar base de datos
                if (valorObjetado != fac.ValorTotalGlosado)
                {
                    var valAnt = fac.ValorTotalGlosado;
                    fac.ValorTotalGlosado = valorObjetado;
                    _pg.FacturasGlosa.Update(fac);

                    corregidas.Add(new
                    {
                        codigoFactura   = fac.CodigoFactura,
                        valorAnterior   = valAnt,
                        valorCorregido  = valorObjetado,
                        fuente          = fuente
                    });
                }
                else if (valorObjetado == 0)
                {
                    yaLimpias.Add(fac.CodigoFactura);
                }
            }
            catch (Exception ex)
            {
                errores.Add($"{fac.CodigoFactura}: {ex.Message[..Math.Min(ex.Message.Length, 80)]}");
            }
        }

        if (corregidas.Any())
            await _pg.SaveChangesAsync();

        return Ok(new
        {
            totalCandidatas  = candidatas.Count,
            totalCorregidas  = corregidas.Count,
            totalYaLimpias   = yaLimpias.Count,
            totalSinPdf      = sinPdf.Count,
            totalErrores     = errores.Count,
            corregidas,
            sinPdf,
            errores
        });
    }

    private static decimal ParsePesoValue(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        raw = raw.Trim().Replace("$", "").Replace(" ", "");

        if (raw.Contains(",") && raw.Contains("."))
        {
            if (raw.IndexOf(",") < raw.IndexOf("."))
            {
                raw = raw.Replace(",", "");
            }
            else
            {
                raw = raw.Replace(".", "").Replace(",", ".");
            }
        }
        else if (raw.Contains(","))
        {
            int countComas = raw.Count(c => c == ',');
            if (countComas > 1)
            {
                raw = raw.Replace(",", "");
            }
            else
            {
                int commaIdx = raw.IndexOf(",");
                if (commaIdx == raw.Length - 3)
                {
                    raw = raw.Replace(",", ".");
                }
                else
                {
                    raw = raw.Replace(",", "");
                }
            }
        }
        else if (raw.Contains("."))
        {
            int countPuntos = raw.Count(c => c == '.');
            if (countPuntos > 1)
            {
                raw = raw.Replace(".", "");
            }
            else
            {
                int dotIdx = raw.IndexOf(".");
                if (dotIdx != raw.Length - 3)
                {
                    raw = raw.Replace(".", "");
                }
            }
        }

        return decimal.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var val) ? val : 0;
    }

    private static bool IsSuspiciousPage(string pageText, out string reason, out string matchedKeyword)
    {
        reason = string.Empty;
        matchedKeyword = string.Empty;

        // 1. Verificar campos de valor objetado/glosa
        var matches = Regex.Matches(pageText, @"(?:valor\s+(?:objetado|glosa|de\s+la\s+glosa|de\s+objeci[oó]n)|total\s+objetado|total\s+glosa)\s*[:$]*\s*([0-9.,]+)", RegexOptions.IgnoreCase);
        
        bool hasObjectionField = false;
        bool hasPositiveObjectionField = false;
        string matchedValueStr = string.Empty;

        foreach (Match match in matches)
        {
            if (match.Groups.Count > 1)
            {
                hasObjectionField = true;
                var valStr = match.Groups[1].Value.Replace("$", "").Replace(" ", "").Trim();
                
                decimal val = 0;
                bool parsed = decimal.TryParse(valStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val)
                              || decimal.TryParse(valStr, System.Globalization.NumberStyles.Any, new System.Globalization.CultureInfo("es-CO"), out val);

                if (parsed && val > 0)
                {
                    hasPositiveObjectionField = true;
                    matchedValueStr = val.ToString("N0");
                    matchedKeyword = match.Value;
                }
                else if (!parsed && Regex.IsMatch(valStr, @"[1-9]"))
                {
                    hasPositiveObjectionField = true;
                    matchedValueStr = valStr;
                    matchedKeyword = match.Value;
                }
            }
        }

        if (hasObjectionField)
        {
            if (hasPositiveObjectionField)
            {
                reason = $"Valor Objetado > 0 de ${matchedValueStr} detectado.";
                return true;
            }
            else
            {
                // Si el campo de objeción está explícitamente en 0, confiamos en él y no lo marcamos sospechoso
                return false;
            }
        }

        // 2. Si no hay campo explícito de valor objetado, buscamos términos narrativos sospechosos,
        // eliminando el boilerplate común.
        var normalizedText = pageText.Replace("\r", " ").Replace("\n", " ").ToLower();
        
        normalizedText = normalizedText.Replace("favor citar el número de siniestro en caso de respuesta de objeción", "");
        normalizedText = normalizedText.Replace("favor citar el numero de siniestro en caso de respuesta de objecion", "");
        normalizedText = normalizedText.Replace("en caso de respuesta de objeción", "");
        normalizedText = normalizedText.Replace("en caso de respuesta de objecion", "");

        var keywords = new[] { "se objeta", "valor objetado", "valor glosa", "devuelto", "devolución", "devolucion", "diferencia por" };
        foreach (var kw in keywords)
        {
            if (normalizedText.Contains(kw))
            {
                reason = $"Se detectó el término sospechoso '{kw}'.";
                matchedKeyword = kw;
                return true;
            }
        }

        return false;
    }

    private string ExtractContext(string text, string keyword)
    {
        if (string.IsNullOrEmpty(keyword)) return string.Empty;
        int idx = text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase);
        if (idx == -1) return string.Empty;
        int start = Math.Max(0, idx - 40);
        int end = Math.Min(text.Length, idx + keyword.Length + 40);
        var sub = text.Substring(start, end - start).Replace("\r", " ").Replace("\n", " ");
        return "..." + sub + "...";
    }
}
