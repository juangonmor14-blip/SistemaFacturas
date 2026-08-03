using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Facturas.Core.Data;
using Facturas.Core.Models;
using Microsoft.Extensions.Logging;

namespace ApiFacturas.Services;

public class FacturaPostgresService
{
    private readonly PostgresDbContext _pgContext;
    private readonly ILogger<FacturaPostgresService> _logger;

    public FacturaPostgresService(PostgresDbContext pgContext, ILogger<FacturaPostgresService> logger)
    {
        _pgContext = pgContext;
        _logger = logger;
    }

    public async Task InsertarFacturasYGlosasAsync(
        string idCorreo,
        string correoOrigen,
        string rutaPdf,
        List<FacturaJsonResult> facturasList,
        DateTime? fechaCorreo = null)
    {
        using var transaction = await _pgContext.Database.BeginTransactionAsync();
        try
        {
            foreach (var facJson in facturasList)
            {
                string prefix = new string(facJson.codigo_factura.TakeWhile(char.IsLetter).ToArray());

                var itemsSum = facJson.glosas?.Sum(g => g.valor_objetado) ?? 0;
                var valorGlosado = facJson.valor_glosado;

                // ── VALIDACIÓN DEFENSIVA MULTI-FUENTE ────────────────────────────────────
                // Problema: en PDFs multi-factura de 25+ páginas procesados en chunks de 8,
                // la IA puede ver solo ALGUNOS ítems (chunk 1) y reportar un valor parcial
                // (ej: $1,164,540) cuando el real es mayor (ej: $1,709,244).
                // La condición anterior (solo si valorGlosado==0) no atrapaba este caso.
                //
                // Solución: SIEMPRE tomar el MÁXIMO entre las tres fuentes de verdad:
                //   1. itemsSum:      suma de ítems individuales extraídos por la IA
                //   2. valorGlosado:  valor_glosado reportado directamente por la IA
                //   3. diferenciaPago: total_valor_factura - valor_pagado (siempre exacto)
                //
                // Caso FEL146260: AI=$1,164,540, diferencia=$13,022,072-$11,312,828=$1,709,244
                //                 → Math.Max gana con $1,709,244 ✓
                decimal diferenciaPago = 0;
                if (facJson.valor_pagado > 0
                    && facJson.total_valor_factura > 0
                    && facJson.total_valor_factura > facJson.valor_pagado)
                {
                    var diff = facJson.total_valor_factura - facJson.valor_pagado;
                    // Umbral $500 para ignorar diferencias de redondeo
                    if (diff >= 500)
                        diferenciaPago = diff;
                }

                var valorFinal = new[] { itemsSum, valorGlosado, diferenciaPago }.Max();

                if (valorFinal != valorGlosado)
                {
                    _logger.LogWarning(
                        "[VALIDACIÓN DEFENSIVA] Factura {Codigo}: corrigiendo valor_glosado. " +
                        "IA={Ai:N0} | itemsSum={Items:N0} | diferenciaPago={Dif:N0} | FINAL={Final:N0}",
                        facJson.codigo_factura, valorGlosado, itemsSum, diferenciaPago, valorFinal);
                }
                valorGlosado = valorFinal;
                // ────────────────────────────────────────────────────────────────────────

                var facturaDb = new FacturaGlosa
                {
                    CodigoFactura = facJson.codigo_factura,
                    PrefijoFactura = prefix,
                    ValorTotalGlosado = valorGlosado,
                    TotalValorFactura = facJson.total_valor_factura,
                    HojaInicio = facJson.hoja_inicio,
                    HojaFin = facJson.hoja_fin,
                    EmpresaObjecion = facJson.empresa_objecion,
                    CorreoOrigen = correoOrigen,
                    RutaPdf = rutaPdf,
                    IdCorreo = idCorreo,
                    FechaCreacion = fechaCorreo?.ToUniversalTime() ?? DateTime.UtcNow,
                    EstadoAuditoria = "Pendiente"
                };

                _pgContext.FacturasGlosa.Add(facturaDb);
                await _pgContext.SaveChangesAsync();

                if (facJson.glosas != null && facJson.glosas.Any())
                {
                    foreach (var glosaJson in facJson.glosas)
                    {
                        var motivoDb = new MotivoGlosa
                        {
                            CodigoFactura = facJson.codigo_factura,
                            TipoObjecion = glosaJson.tipo_objecion ?? "GL",
                            ValorObjetado = glosaJson.valor_objetado,
                            Motivo = glosaJson.motivo,
                            Motivos = glosaJson.motivos,
                            CodigoItemFac = glosaJson.codigo_item_fac,
                            CodigoDetalleObje = glosaJson.codigo_detalle_obje,
                            FechaCreacion = DateTime.UtcNow
                        };
                        _pgContext.MotivosGlosa.Add(motivoDb);
                    }
                }
            }

            await _pgContext.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger.LogInformation("Inserción finalizada en PostgreSQL para el correo {IdCorreo}", idCorreo);
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Error insertando en PostgreSQL para el correo {IdCorreo}", idCorreo);
            throw;
        }
    }

    public async Task SincronizarMetricasTokensAsync(long input, long output)
    {
        try {
            var mInput = await _pgContext.SistemaMetricas.FindAsync("TotalInputTokens");
            if (mInput == null) {
                mInput = new SistemaMetrica { Clave = "TotalInputTokens", Valor = input, UltimaActualizacion = DateTime.UtcNow };
                _pgContext.SistemaMetricas.Add(mInput);
            } else {
                mInput.Valor = input;
                mInput.UltimaActualizacion = DateTime.UtcNow;
            }

            var mOutput = await _pgContext.SistemaMetricas.FindAsync("TotalOutputTokens");
            if (mOutput == null) {
                mOutput = new SistemaMetrica { Clave = "TotalOutputTokens", Valor = output, UltimaActualizacion = DateTime.UtcNow };
                _pgContext.SistemaMetricas.Add(mOutput);
            } else {
                mOutput.Valor = output;
                mOutput.UltimaActualizacion = DateTime.UtcNow;
            }

            await _pgContext.SaveChangesAsync();
        } catch { }
    }

    /// <summary>
    /// Persiste el costo y métricas de una llamada a OpenAI por PDF procesado.
    /// Tarifa gpt-4o: $2.50/1M tokens entrada, $10.00/1M tokens salida.
    /// </summary>
    public async Task GuardarAuditCostoAsync(AuditCostoOperacion auditoria)
    {
        try
        {
            // Calcular costo USD según tarifas gpt-4o
            const decimal tarifaEntrada = 2.50m / 1_000_000m;
            const decimal tarifaSalida  = 10.00m / 1_000_000m;
            auditoria.CostoUsd = (auditoria.TokensEntrada * tarifaEntrada)
                                + (auditoria.TokensSalida  * tarifaSalida);

            _pgContext.AuditCostos.Add(auditoria);
            await _pgContext.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning("No se pudo guardar audit_costos_operacion: {Msg}", ex.Message);
        }
    }

    /// <summary>
    /// Persiste las métricas de un ciclo completo del worker IMAP.
    /// </summary>
    public async Task GuardarAuditCicloWorkerAsync(AuditRendimientoWorker ciclo)
    {
        try
        {
            _pgContext.AuditRendimientoWorker.Add(ciclo);
            await _pgContext.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning("No se pudo guardar audit_rendimiento_worker: {Msg}", ex.Message);
        }
    }
}


// DTOs para deserializar la respuesta de OpenAI
public class FacturaJsonResult
{
    public string codigo_factura { get; set; } = string.Empty;
    public decimal valor_glosado { get; set; }
    public decimal total_valor_factura { get; set; }
    /// <summary>
    /// Valor pagado / aceptado / liquidado por la aseguradora.
    /// Se usa como validación defensiva: si valor_glosado == 0 pero
    /// total_valor_factura > valor_pagado, la diferencia se asigna como glosa.
    /// </summary>
    public decimal valor_pagado { get; set; }
    public int? hoja_inicio { get; set; }
    public int? hoja_fin { get; set; }
    public string? empresa_objecion { get; set; }
    public List<GlosaJsonResult> glosas { get; set; } = new();
}

public class GlosaJsonResult
{
    public string? tipo_objecion { get; set; }
    public decimal valor_objetado { get; set; }
    public string? motivo { get; set; }
    public string? motivos { get; set; }
    public string? codigo_item_fac { get; set; }
    public string? codigo_detalle_obje { get; set; }
}

public class RootOpenAIResult
{
    public List<FacturaJsonResult> facturas { get; set; } = new();
}
