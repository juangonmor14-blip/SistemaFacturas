using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Facturas.Core.Services;

/// <summary>
/// Resultado de extracción de una sola reclamación dentro del PDF.
/// </summary>
public record ReclamacionExtraida(string NumeroReclamacion, decimal ValorObjetadoActual);

public class PdfParserService : IPdfParser
{
    public (string NumeroFactura, DateTime? Fecha, string Proveedor, decimal Monto)? ExtractData(string pdfPath)
    {
        // Devuelve la primera reclamación encontrada (para compatibilidad con interfaz original).
        var todas = ExtractAllReclamaciones(pdfPath);
        if (todas == null || todas.Count == 0) return null;

        var primera = todas[0];
        return (primera.NumeroReclamacion, null, "SOAT", primera.ValorObjetadoActual);
    }

    /// <summary>
    /// Extrae TODAS las reclamaciones del PDF de liquidación SOAT.
    /// Ej: FEL142996 → 32600, FEL143261 → 749733, FEL143093 → 222767
    /// </summary>
    public List<ReclamacionExtraida>? ExtractAllReclamaciones(string pdfPath)
    {
        try
        {
            using var document = PdfDocument.Open(pdfPath);
            var text = string.Empty;

            foreach (var page in document.GetPages())
                text += ContentOrderTextExtractor.GetText(page) + "\n";

            var resultados = new List<ReclamacionExtraida>();

            // Estrategia 1: Formato SOAT Seguros Mundial.
            // Busca bloques que contengan "Número de reclamación : FEL######"
            // seguidos de "Valor Objetado Actual : $xxx,xxx"
            var patronBloque = new Regex(
                @"N[uú]mero\s+de\s+reclamaci[oó]n\s*[:\s]+([A-Z]{2,3}\d{5,7})",
                RegexOptions.IgnoreCase);

            var patronValorObjetadoActual = new Regex(
                @"Valor\s+Objetado\s+Actual\s*[:\s]+\$?([\d\.,]+)",
                RegexOptions.IgnoreCase);

            // También buscamos el número de reclamación de la tabla resumen inicial
            // "Número de reclamación Orden de Pago ..."
            // Para cada FEL encontrado, buscamos el valor objetado actual más cercano
            var allReclamaciones = patronBloque.Matches(text);
            var allValores = patronValorObjetadoActual.Matches(text);

            // Si hay coincidencias de FEL y de valores en misma cantidad, aparearlos:
            if (allReclamaciones.Count > 0 && allValores.Count > 0)
            {
                for (int i = 0; i < allReclamaciones.Count; i++)
                {
                    var numRec = allReclamaciones[i].Groups[1].Value.Trim();
                    // Solo el número puro (quitar prefijo letras)
                    var numPuro = Regex.Replace(numRec, @"[^0-9]", "");

                    // Buscar el valor objetado actual DESPUÉS de esta posición en el texto
                    decimal valorObjetado = 0;
                    var posicion = allReclamaciones[i].Index;
                    var siguienteValor = allValores
                        .Cast<Match>()
                        .FirstOrDefault(v => v.Index > posicion);

                    if (siguienteValor != null)
                    {
                        var valorStr = siguienteValor.Groups[1].Value.Trim()
                            .Replace(".", "")
                            .Replace(",", ".");
                        decimal.TryParse(valorStr, NumberStyles.Any, CultureInfo.InvariantCulture, out valorObjetado);
                    }

                    resultados.Add(new ReclamacionExtraida(numPuro, valorObjetado));
                }
                return resultados;
            }

            // Estrategia 2: Fallback - buscar cualquier número de factura con formato conocido
            // (FFE######, FEL######, solo números grandes, etc.)
            var patronFallback = new Regex(
                @"(?:Factura|Reclamac|N[uú]m\.?)[:\s#°]*([A-Z]{0,3}\d{4,7})",
                RegexOptions.IgnoreCase);
            var matchFallback = patronFallback.Match(text);
            if (matchFallback.Success)
            {
                var numFull = matchFallback.Groups[1].Value.Trim();
                var numPuro = Regex.Replace(numFull, @"[^0-9]", "");

                // Buscar el primer valor objetado o monto total
                var montoMatch = patronValorObjetadoActual.Match(text);
                decimal monto = 0;
                if (montoMatch.Success)
                {
                    var montoStr = montoMatch.Groups[1].Value.Trim()
                        .Replace(".", "")
                        .Replace(",", ".");
                    decimal.TryParse(montoStr, NumberStyles.Any, CultureInfo.InvariantCulture, out monto);
                }
                resultados.Add(new ReclamacionExtraida(numPuro, monto));
                return resultados;
            }

            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
