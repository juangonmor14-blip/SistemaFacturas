using System.Collections.Generic;

namespace Facturas.Core.Services;

public interface IPdfParser
{
    /// <summary>
    /// Parses a PDF file and extracts relevant invoice data.
    /// </summary>
    /// <param name="pdfPath">Absolute path to the downloaded PDF.</param>
    /// <returns>A tuple with the extracted fields, or null if parsing fails.</returns>
    (string NumeroFactura, DateTime? Fecha, string Proveedor, decimal Monto)? ExtractData(string pdfPath);

    /// <summary>
    /// Extrae TODAS las reclamaciones de un PDF de liquidación SOAT.
    /// </summary>
    List<ReclamacionExtraida>? ExtractAllReclamaciones(string pdfPath);
}
