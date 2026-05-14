using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Facturas.Core.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using PDFtoImage;
using SkiaSharp;

namespace ApiFacturas.Services;

public class PdfProcessorService
{
    private readonly FacturaPostgresService _facturaPostgresService;
    private readonly ILogger<PdfProcessorService> _logger;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;

    // Métricas en memoria para el dashboard
    public static int TotalProcesados { get; private set; }
    public static int TotalFlujoNormal { get; private set; }
    public static int TotalFallback { get; private set; }

    public PdfProcessorService(
        FacturaPostgresService facturaPostgresService,
        ILogger<PdfProcessorService> logger,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory)
    {
        _facturaPostgresService = facturaPostgresService;
        _logger = logger;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
    }

    public async Task ProcessPdfAttachmentAsync(string idCorreo, string fileDic, string correoOrigen)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var apiKey = _configuration["OpenAISettings:ApiKey"];
            var model = _configuration["OpenAISettings:Model"] ?? "gpt-4-turbo";

            if (string.IsNullOrEmpty(apiKey))
            {
                _logger.LogError("OpenAI API Key no esta configurada.");
                return;
            }

            var httpClient = _httpClientFactory.CreateClient();
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            // Extender timeout para procesar imágenes con Vision (suele demorar un poco más)
            httpClient.Timeout = TimeSpan.FromMinutes(5);

            TotalProcesados++;

            // 1. EXTRAER TEXTO PRINCIPAL
            var pdfText = ExtractTextFromPdf(fileDic);
            string? promptResult = null;

            // 2. RUTEADOR DE FLUJO (TEXTO vs VISIÓN)
            if (IsTextValid(pdfText))
            {
                _logger.LogInformation("Texto válido extraído vía PdfPig. Flujo Normal Activado. [{File}]", Path.GetFileName(fileDic));
                TotalFlujoNormal++;
                promptResult = await CallChatCompletionsTextAsync(httpClient, model, pdfText);
            }
            else
            {
                _logger.LogInformation("PDF ilegible (Imagen/Escaneo). Fallback Vision Activado. [{File}]", Path.GetFileName(fileDic));
                TotalFallback++;
                promptResult = await ProcessWithFallbackAsync(httpClient, model, fileDic);
            }

            if (string.IsNullOrEmpty(promptResult))
            {
                _logger.LogWarning("OpenAI no devolvió JSON o falló la extracción.");
                return;
            }

            // LIMPIEZA DEL JSON (Remover ```json ...)
            var cleanJson = promptResult.Trim();
            if (cleanJson.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
                cleanJson = cleanJson.Substring(7);
            else if (cleanJson.StartsWith("```"))
                cleanJson = cleanJson.Substring(3);

            if (cleanJson.EndsWith("```"))
                cleanJson = cleanJson.Substring(0, cleanJson.Length - 3);

            cleanJson = cleanJson.Trim();

            // ─────────────────────────────────────────────────────────────────
            // NORMALIZACIÓN DE VALORES NUMÉRICOS
            // Estrategia: tomar el número de mayor magnitud del campo.
            // Razón: en SOAT Colombia, si la IA mezcla texto con el valor
            // (ej: "Ver hoja 12 valor 500000" o "9991 - 150000"),
            // el valor monetario real siempre es el número más grande.
            // Cubre también formato colombiano: "1.500.000" → 1500000
            // ─────────────────────────────────────────────────────────────────
            cleanJson = System.Text.RegularExpressions.Regex.Replace(
                cleanJson,
                @"""(valor_objetado|total_valor_factura|valor_glosado)""\s*:\s*""([^""]+)""",
                match =>
                {
                    var field   = match.Groups[1].Value;
                    var content = match.Groups[2].Value;

                    // Normalizar formato colombiano antes de extraer números:
                    // "1.500.000" → quitar puntos de miles
                    // "1.500.000,50" → quitar puntos, reemplazar coma por punto
                    // Para SOAT los valores son siempre enteros o con máximo 2 dec.
                    content = content.Replace(",", ".");           // coma → punto decimal
                    // Si hay múltiples puntos, todos son miles menos posiblemente el último
                    var partes = content.Split('.');
                    if (partes.Length > 2)
                    {
                        // Múltiples puntos → todos son separadores de miles, quitar todos
                        content = string.Concat(partes);
                    }
                    // Si hay exactamente un punto y la parte derecha tiene 3 dígitos → miles
                    else if (partes.Length == 2 && partes[1].TrimEnd().Length == 3 
                             && partes[1].All(char.IsDigit))
                    {
                        content = partes[0] + partes[1];
                    }
                    // Si la parte derecha tiene 1-2 dígitos → decimal real, dejar como está
                    // (raro en SOAT pero no rompemos nada)

                    // Extraer todos los números enteros del string limpio
                    var numeros = System.Text.RegularExpressions.Regex.Matches(
                        content, @"\d+");

                    if (!numeros.Any()) return $@"""{field}"": 0";

                    // Tomar el de mayor magnitud (estrategia SOAT)
                    long mayor = numeros
                        .Select(m => long.TryParse(m.Value, out long v) ? v : 0L)
                        .Max();

                    return $@"""{field}"": {mayor}";
                });

            // PARSEO
            RootOpenAIResult? parsedResult = null;
            try
            {
                parsedResult = JsonSerializer.Deserialize<RootOpenAIResult>(cleanJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error parseando el JSON devuelto por OpenAI. Obtenido: {Json}", cleanJson);
                SystemHealthMonitor.LogAlert("Fallo IA Parsing", "El JSON devuelto por OpenAI no es válido.", Path.GetFileName(fileDic));
                return;
            }

            if (parsedResult?.facturas == null || !parsedResult.facturas.Any())
            {
                _logger.LogInformation("La IA no detectó facturas válidas en este documento.");
                return;
            }

            var facturasValidas = parsedResult.facturas
                .Where(f => !string.IsNullOrEmpty(f.codigo_factura) &&
                            (f.codigo_factura.StartsWith("FEL", StringComparison.OrdinalIgnoreCase) ||
                             f.codigo_factura.StartsWith("FFE", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (!facturasValidas.Any())
            {
                _logger.LogInformation("Después del filtrado, no hay facturas válidas (FEL/FFE).");
                return;
            }

            // GUARDAR EN BASE DE DATOS
            await _facturaPostgresService.InsertarFacturasYGlosasAsync(idCorreo, correoOrigen, fileDic, facturasValidas);
            _logger.LogInformation("✅ Procesamiento completado para {IdCorreo}. Insertadas {Count} facturas.", idCorreo, facturasValidas.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "❌ Error crítico procesando archivo {FileName} de {IdCorreo}", fileDic, idCorreo);
            SystemHealthMonitor.LogAlert("Error Crítico PDF", ex.Message, Path.GetFileName(fileDic));
            throw;
        }
        finally
        {
            sw.Stop();
            SystemHealthMonitor.AddAiProcessingTime(sw.Elapsed.TotalSeconds);
        }
    }

    /// <summary>
    /// Validador inteligente de calidad de texto extraído
    /// </summary>
    private bool IsTextValid(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Length < 300) return false;

        var wordsCount = text.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
        if (wordsCount < 15) return false;

        bool hasNumbers = text.Any(char.IsDigit);
        if (!hasNumbers) return false;

        var lower = text.ToLower();
        if (!lower.Contains("factura") && !lower.Contains("valor") && !lower.Contains("$") && !lower.Contains("cop") && !lower.Contains("total"))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Extrae texto directamente combinando PdfPig
    /// </summary>
    private string ExtractTextFromPdf(string pdfPath)
    {
        var text = new StringBuilder();
        try
        {
            using var document = PdfDocument.Open(pdfPath);
            foreach (var page in document.GetPages())
            {
                text.AppendLine(ContentOrderTextExtractor.GetText(page));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Fallo en PdfPig extrayendo {File}. Probable encriptación o daño. {Msg}", pdfPath, ex.Message);
        }
        return text.ToString();
    }

    /// <summary>
    /// Flujo Normal (Texto)
    /// </summary>
    private async Task<string?> CallChatCompletionsTextAsync(HttpClient httpClient, string model, string pdfText)
    {
        _logger.LogInformation("Solicitando Chat/Completions (Texto)");

        var payload = new
        {
            model = model,
            messages = new[]
            {
                new { role = "system", content = GetSystemPrompt() },
                new { role = "user", content = $"Texto extraido del PDF:\n\n{pdfText}" }
            },
            temperature = 0.0,
            response_format = new { type = "json_object" }
        };

        return await ExecuteOpenAICall(httpClient, payload);
    }

    /// <summary>
    /// Flujo Fallback (Convertir a Imágenes y llamar a Vision API)
    /// </summary>
    private async Task<string?> ProcessWithFallbackAsync(HttpClient httpClient, string model, string pdfPath)
    {
        _logger.LogInformation("Iniciando rasterización de PDF a imágenes...");
        
        var imagesBytes = new List<byte[]>();

        try
        {
            var pdfBytes = await File.ReadAllBytesAsync(pdfPath);
            // PDFtoImage transforma cada página en un bitmap SKBitmap
            var skImages = Conversion.ToImages(pdfBytes); 
            
            int pageMax = Math.Min(skImages.Count(), 20); // Hard limit to avoid giant payloads
            var skImagesList = skImages.Take(pageMax).ToList();

            foreach (var skiaImage in skImagesList)
            {
                // Compactar a jpeg para ahorrar tokens
                using var skData = skiaImage.Encode(SKEncodedImageFormat.Jpeg, 80);
                imagesBytes.Add(skData.ToArray());
                skiaImage.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error rasterizando el PDF a imagen.");
            throw;
        }

        var contentArray = new List<object>
        {
            new { type = "text", text = "Por favor extrae la información requerida leyendo esta(s) imagen(es) de factura/glosa médica." }
        };

        foreach (var imgBase64 in imagesBytes.Select(Convert.ToBase64String))
        {
            contentArray.Add(new
            {
                type = "image_url",
                image_url = new { url = $"data:image/jpeg;base64,{imgBase64}", detail = "high" }
            });
        }

        _logger.LogInformation("Enviando {Count} imágenes a OpenAI Vision API...", imagesBytes.Count);

        // API de Vision soporta json_object también
        var payload = new
        {
            model = model,
            messages = new object[]
            {
                new { role = "system", content = GetSystemPrompt() },
                new { role = "user", content = contentArray }
            },
            temperature = 0.0,
            response_format = new { type = "json_object" },
            max_tokens = 4096
        };

        return await ExecuteOpenAICall(httpClient, payload);
    }

    private async Task<string?> ExecuteOpenAICall(HttpClient httpClient, object payload)
    {
        var jsonPayload = JsonSerializer.Serialize(payload);
        using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

        var response = await httpClient.PostAsync("https://api.openai.com/v1/chat/completions", content);

        if (!response.IsSuccessStatusCode)
        {
            var err = await response.Content.ReadAsStringAsync();
            throw new Exception($"Error de OpenAI: {response.StatusCode} - {err}");
        }

        var responseString = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(responseString);

        // Capturar tokens consumidos
        try
        {
            var usage = doc.RootElement.GetProperty("usage");
            int inputTokens  = usage.GetProperty("prompt_tokens").GetInt32();
            int outputTokens = usage.GetProperty("completion_tokens").GetInt32();
            SystemHealthMonitor.AddTokenUsage(inputTokens, outputTokens);
            
            // Persistir métricas de forma asíncrona en la DB
            await _facturaPostgresService.SincronizarMetricasTokensAsync(
                SystemHealthMonitor.TotalInputTokens, 
                SystemHealthMonitor.TotalOutputTokens);

            _logger.LogInformation("Tokens: {Input} entrada + {Output} salida = {Total} | Costo total acumulado: ${Cost:F4} USD",
                inputTokens, outputTokens, inputTokens + outputTokens, SystemHealthMonitor.CostoTotalUSD);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("No se pudo leer campo 'usage' de OpenAI: {Msg}", ex.Message);
        }

        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
    }

    private string GetSystemPrompt()
    {
        return @"Actúa como un auditor médico experto en liquidación SOAT Colombia.

OBJETIVO:
Extraer facturas cuyo número inicie con FEL o FFE y generar JSON estructurado. 

REGLAS CRÍTICAS:
1. Extraer TODAS las facturas (limpias o glosadas). Si la factura NO tiene glosas ni devoluciones (Factura Radicada), devuélvela con el campo 'glosas' vacío [] y el 'valor_glosado' en 0.
2. Si existen Glosas o Devoluciones, el valor_glosado será:
   - Valor Objetado Actual > 0
   - O la suma de valores_objetados de ítems > 0 si no existe total
   - O existen devoluciones con valores numéricos > 0.
3. Unificar facturas repetidas y sumar glosas.
4. NO usar totales generales del archivo ni resúmenes globales.

REGLAS ESPECIALES DEVOLUCIONES:
- Detectar palabras clave: 'DEVOLUCIÓN', 'DEVUELTO', 'RECHAZADO', 'NO RECONOCIDO', 'DEVOLUCION DE CUENTA'.
- Tratar valores asociados como valor_objetado vigente.
- Generar objecion aunque no exista 'Valor Objetado Actual'.
- Clasificar tipo_objecion de estos casos como 'Devoluciones'.

DETECCIÓN DE FACTURA:
- Una factura inicia cuando aparece 'Número de reclamación' + código FEL o FFE.
- La factura termina cuando aparece 'Total', 'Valor de Reclamación' o 'Valor total cobrado'.
- Las facturas pueden ocupar múltiples páginas; continuar extrayendo hasta detectar explícitamente la fila TOTAL o fin de tabla.
- Si la tabla continúa en otra página sin encabezado, asumir continuidad.

EXTRACCIÓN DE VALORES:
- total_valor_factura:
  - 'Valor de Reclamación'
  - 'Valor total'
  - 'Valor total cobrado'
  - 'VTC'
  - o suma de ítems facturados si no existe total.
- valor_glosado:
  - Prioridad 1: 'Valor Objetado Actual'
  - Prioridad 2: suma columna 'Valor objetado actual'
  - Prioridad 3: 'Objeción total'
  - Prioridad 4: valores asociados a devoluciones.

VALIDACIÓN:
- Si 'Valor Objetado Actual' existe y >0, usarlo como valor_glosado definitivo.
- Ignorar 'Valor Objetado Inicial', 'Anterior', 'Histórico'.

PAGINACIÓN:
- hoja_inicio: primera página donde aparece la tabla de la factura.
- hoja_fin: página donde aparece TOTAL o la última hoja que contenga ítems de esa factura.

EMPRESA OBJECIÓN:
- Detectar aseguradora del encabezado o pie.
- Normalizar a: PREVISORA, SURA, SEGUROS MUNDIAL, AXA, BOLIVAR, POSITIVA.

GLOSAS (Solo si las hay, sino dejar array vacío):
Para cada ítem objetado o devuelto:
- tipo_objecion: Tarifas, Soporte, Autorizacion, Cobertura, Pertinencia, Devoluciones, Respuestas a glosas o devoluciones, Codificacion, Duplicidad, Temporalidad.
- codigo: código procedimiento o insumo.
- descripcion: texto completo.
- codigo_descripccion: código de glosa (9991, 9971, 7348, 6.08 u otro).
- valor_objetado: valor objetado o devuelto.
- observacion_detallada: copiar observación completa.

FECHAS:
- Formato YYYY-MM-DD.
- Si no existe fecha específica de factura, usar fecha general del documento.

ESTRUCTURA JSON EXACTA REQUERIDA (NO AGREGUES TEXTO ADICIONAL):
{
  ""facturas"": [
    {
      ""codigo_factura"": ""FEL12345"",
      ""fecha_registro"": ""2026-04-25"",
      ""prefijo_factura"": ""FEL"",
      ""valor_glosado"": 0,
      ""total_valor_factura"": 1000.0,
      ""hoja_inicio"": 1,
      ""hoja_fin"": 1,
      ""empresa_objecion"": ""SURA"",
      ""glosas"": [
        {
          ""tipo_objecion"": ""GL"",
          ""codigo"": ""001"",
          ""descripcion"": """",
          ""codigo_descripccion"": ""9991"",
          ""valor_objetado"": 500.0,
          ""observacion_detallada"": ""Motivo exacto extraído""
        }
      ]
    }
  ]
}

Si un campo numérico no existe usar 0. Si un campo de texto no existe usar null. NO inventar valores.";
    }
}
