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
        List<FacturaJsonResult> facturasList)
    {
        using var transaction = await _pgContext.Database.BeginTransactionAsync();
        try
        {
            foreach (var facJson in facturasList)
            {
                string prefix = new string(facJson.codigo_factura.TakeWhile(char.IsLetter).ToArray());

                var facturaDb = new FacturaGlosa
                {
                    CodigoFactura = facJson.codigo_factura,
                    PrefijoFactura = prefix,
                    ValorTotalGlosado = facJson.glosas?.Sum(g => g.valor_objetado) ?? 0,
                    TotalValorFactura = facJson.total_valor_factura,
                    HojaInicio = facJson.hoja_inicio,
                    HojaFin = facJson.hoja_fin,
                    EmpresaObjecion = facJson.empresa_objecion,
                    CorreoOrigen = correoOrigen,
                    RutaPdf = rutaPdf,
                    IdCorreo = idCorreo,
                    FechaCreacion = DateTime.UtcNow,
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
}

// DTOs para deserializar la respuesta de OpenAI
public class FacturaJsonResult
{
    public string codigo_factura { get; set; } = string.Empty;
    public decimal total_valor_factura { get; set; }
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
