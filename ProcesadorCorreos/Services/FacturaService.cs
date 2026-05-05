using System;
using System.Linq;
using System.Threading.Tasks;
using Facturas.Core.Data;
using Facturas.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ProcesadorCorreos.Services;

public class FacturaService
{
    private readonly SqlServerDbContext _sqlContext;
    private readonly PostgresDbContext _pgContext;
    private readonly ILogger<FacturaService> _logger;

    public FacturaService(SqlServerDbContext sqlContext, PostgresDbContext pgContext, ILogger<FacturaService> logger)
    {
        _sqlContext = sqlContext;
        _pgContext = pgContext;
        _logger = logger;
    }

    /// <summary>
    /// Intenta registrar una objeción (Glosa o Devolución) basándose en la factura leída de un PDF.
    /// </summary>
    public async Task ProcessObjecionAsync(string numeroFactura, decimal montoObjetadoPDF, string correoOrigen)
    {
        try
        {
            var cleanFacturaId = numeroFactura.Trim();
            
            // 1. Quitar el prefijo, ej. si viene FFE12345 separamos
            int idSucursal = 1;
            string codigoLimpio = cleanFacturaId;
            if (cleanFacturaId.StartsWith("FFE", StringComparison.OrdinalIgnoreCase))
            {
                idSucursal = 2;
                codigoLimpio = cleanFacturaId.Substring(3);
            }

            // 2. Buscar en SQL Server la factura correspondiente
            var factura = await _sqlContext.Facturas
                .FirstOrDefaultAsync(f => f.NumeroFactura == codigoLimpio && f.IdSucursal == idSucursal);

            if (factura == null)
            {
                _logger.LogWarning("Factura {Numero} no encontrada en la BD. No se puede crear objeción.", cleanFacturaId);
                return;
            }

            // 3. Determinar IdApb consultando primero en Postgres (correosglosas)
            int idApb = factura.IdApb;
            if (idApb == 0) // Si por alguna razón está en 0
            {
                var correoInfo = await _pgContext.CorreosGlosas
                    .FirstOrDefaultAsync(c => EF.Functions.ILike(c.Correo, correoOrigen.Trim()));
                
                if (correoInfo != null && correoInfo.IdApb.HasValue)
                {
                    idApb = correoInfo.IdApb.Value;
                }
            }

            // 4. Determinar si es Glosa o Devolución
            decimal valorFactura = factura.ValorFactura ?? 0;
            string tipoObjecion = "";

            if (montoObjetadoPDF == valorFactura)
            {
                tipoObjecion = "DV"; // Devolución
                _logger.LogInformation("La objeción calculada para {Numero} es Devolución (DV) porque montos coinciden ({Monto}).", cleanFacturaId, montoObjetadoPDF);
            }
            else if (montoObjetadoPDF < valorFactura)
            {
                tipoObjecion = "GL"; // Glosa
                _logger.LogInformation("La objeción calculada para {Numero} es Glosa (GL) porque {MontoObj} < {ValorFac}.", cleanFacturaId, montoObjetadoPDF, valorFactura);
            }
            else
            {
                _logger.LogWarning("El valor objetado ({MontoObj}) es MAYOR al valor facturado ({ValorFac}) para la factura {Numero}. No se inserta objeción.", montoObjetadoPDF, valorFactura, cleanFacturaId);
                return;
            }

            // 5. Insertar Maestra (T_Objeciones_EF)
            var nuevaObjecion = new T_Objeciones_EF
            {
                IdApb = idApb,
                Valor_Objecion = montoObjetadoPDF,
                IdEstado = 22,
                UsuCrea = "IA_Service", // Usuario por defecto para el bot
                FechaCrea = DateTime.UtcNow,
                Fuac = DateTime.UtcNow,
                FechaObjecion = DateTime.UtcNow,
                UsuActual = "IA_Service"
            };

            _sqlContext.Objeciones.Add(nuevaObjecion);
            await _sqlContext.SaveChangesAsync(); // Para obtener el Id generado

            // 6. Insertar Detalle (T_Objeciones_Detalle_EF)
            var detalle = new T_Objeciones_Detalle_EF
            {
                IdObjecion = nuevaObjecion.Id,
                IdFactura = factura.Id,
                Valor_Facturado = valorFactura,
                Valor_Glosado = montoObjetadoPDF,
                TipoObjecion = tipoObjecion,
                Valor_Aceptado = 0,
                Valor_Apagar = 0,
                UsuCrea = "IA_Service",
                FechaCrea = DateTime.UtcNow
            };

            _sqlContext.ObjecionesDetalle.Add(detalle);
            await _sqlContext.SaveChangesAsync();

            _logger.LogInformation("✅ Objeción creada exitosamente. IdObjecion: {IdObj}, IdDetalle: {IdDetalle}", nuevaObjecion.Id, detalle.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error procesando objeción para factura {NumeroFactura}", numeroFactura);
        }
    }
}
