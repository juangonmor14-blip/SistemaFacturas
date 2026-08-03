using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Facturas.Core.Data;
using Facturas.Core.Models;
using Microsoft.Extensions.Logging;

namespace ProcesadorCorreos.Services;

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
                // Determinar el prefijo extrayendo las primeras letras (ej. FEL, FFE)
                string prefix = new string(facJson.codigo_factura.TakeWhile(char.IsLetter).ToArray());

                var itemsSum = facJson.glosas?.Sum(g => g.valor_objetado) ?? 0;
                var valorGlosado = facJson.valor_glosado;

                // Fase 1: Insertar en facturas_glosa
                var facturaDb = new FacturaGlosa
                {
                    CodigoFactura = facJson.codigo_factura,
                    PrefijoFactura = prefix,
                    ValorTotalGlosado = Math.Max(itemsSum, valorGlosado),
                    TotalValorFactura = facJson.total_valor_factura,
                    HojaInicio = facJson.hoja_inicio,
                    HojaFin = facJson.hoja_fin,
                    EmpresaObjecion = facJson.empresa_objecion,
                    CorreoOrigen = correoOrigen,
                    RutaPdf = rutaPdf,
                    IdCorreo = idCorreo,
                    FechaCreacion = DateTime.UtcNow
                };

                _pgContext.FacturasGlosa.Add(facturaDb);
                await _pgContext.SaveChangesAsync(); // Se guarda para asegurar consistencia si hay dependencias manuales (aunque no hay FK estricta)

                // Fase 2: Insertar en motivos_glosa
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
            throw; // Re-throw to be caught by the processor
        }
    }
}

// Clases para deserializar la respuesta de OpenAI
public class FacturaJsonResult
{
    public string codigo_factura { get; set; } = string.Empty;
    public decimal valor_glosado { get; set; }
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
