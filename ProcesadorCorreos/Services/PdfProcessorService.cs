using System;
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

namespace ProcesadorCorreos.Services;

public class PdfProcessorService
{
    private readonly FacturaPostgresService _facturaPostgresService;
    private readonly ILogger<PdfProcessorService> _logger;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;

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
        string? openAiFileId = null;
        try
        {
            var apiKey = _configuration["OpenAISettings:ApiKey"];
            var model = _configuration["OpenAISettings:Model"] ?? "gpt-4o";
            
            if (string.IsNullOrEmpty(apiKey))
            {
                _logger.LogError("OpenAI API Key no esta configurada.");
                return;
            }

            var httpClient = _httpClientFactory.CreateClient();
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            // 1. Upload a OpenAI (/v1/files)
            openAiFileId = await UploadFileToOpenAIAsync(httpClient, fileDic);
            
            // 2. Extraer el texto del PDF para el prompt (ya que chat/completions no lee el fileId de PDFs por sí solo)
            var pdfText = ExtractTextFromPdf(fileDic);

            if (string.IsNullOrWhiteSpace(pdfText))
            {
                _logger.LogWarning("El PDF no contiene texto legible: {File}", fileDic);
                return;
            }

            // 3. Llamar a gpt-4-turbo con prompt SOAT
            var optimizedText = CleanAndOptimizeText(pdfText);
            var promptResult = await CallChatCompletionsAsync(httpClient, model, optimizedText);
            
            // 4. Limpieza del JSON
            if (string.IsNullOrEmpty(promptResult))
            {
                _logger.LogWarning("OpenAI no devolvió un JSON.");
                return;
            }

            var cleanJson = promptResult;
            if (cleanJson.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            {
                cleanJson = cleanJson.Substring(7);
                if (cleanJson.EndsWith("```"))
                {
                    cleanJson = cleanJson.Substring(0, cleanJson.Length - 3);
                }
            }
            else if (cleanJson.StartsWith("```"))
            {
                cleanJson = cleanJson.Substring(3);
                if (cleanJson.EndsWith("```"))
                {
                    cleanJson = cleanJson.Substring(0, cleanJson.Length - 3);
                }
            }
            
            cleanJson = cleanJson.Trim();

            RootOpenAIResult? parsedResult = null;
            try
            {
                // Parseando y validando facturas
                parsedResult = JsonSerializer.Deserialize<RootOpenAIResult>(cleanJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error parseando el JSON devuelto por OpenAI. Obtenido: {Json}", cleanJson);
                return;
            }

            if (parsedResult == null || parsedResult.facturas == null || !parsedResult.facturas.Any())
            {
                _logger.LogInformation("No se detectaron facturas para insertar o el de array es vacio.");
                return;
            }

            // Filtrar facturas cuyo codigo inicie en FEL o FFE
            var facturasValidas = parsedResult.facturas
                .Where(f => !string.IsNullOrEmpty(f.codigo_factura) && 
                            (f.codigo_factura.StartsWith("FEL", StringComparison.OrdinalIgnoreCase) || 
                             f.codigo_factura.StartsWith("FFE", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (!facturasValidas.Any())
            {
                _logger.LogInformation("Después del filtrado, no hay facturas válidas (FEL/FFE). Cortando el flujo.");
                return;
            }

            // 5. Inserción en Postgres
            await _facturaPostgresService.InsertarFacturasYGlosasAsync(idCorreo, correoOrigen, fileDic, facturasValidas);
            _logger.LogInformation("Procesamiento satisfactorio para el correo {IdCorreo}", idCorreo);

        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error critico procesando el archivo final {FileName} desde correo {IdCorreo}", fileDic, idCorreo);
            throw; // Propagar error para etiquetar adecuadamente en GmailTriggerService
        }
        finally
        {
            if (!string.IsNullOrEmpty(openAiFileId))
            {
                // Cleanup file in OpenAI
                await DeleteFileFromOpenAIAsync(openAiFileId);
            }
        }
    }

    private async Task<string?> UploadFileToOpenAIAsync(HttpClient httpClient, string filePath)
    {
        _logger.LogInformation("Subiendo archivo a OpenAI /v1/files: {File}", filePath);
        
        using var content = new MultipartFormDataContent();
        
        var fileBytes = await File.ReadAllBytesAsync(filePath);
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        
        content.Add(fileContent, "file", Path.GetFileName(filePath));
        content.Add(new StringContent("assistants"), "purpose"); // OpenAI requiere purpose

        var response = await httpClient.PostAsync("https://api.openai.com/v1/files", content);
        response.EnsureSuccessStatusCode();

        var responseString = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(responseString);
        var fileId = doc.RootElement.GetProperty("id").GetString();
        
        _logger.LogInformation("Archivo subido. File_id = {Id}", fileId);
        return fileId;
    }

    private async Task<string> CallChatCompletionsAsync(HttpClient httpClient, string model, string pdfText)
    {
        _logger.LogInformation("Enviando texto extraido a OpenAI chat/completions usando {Model}", model);

        string systemPrompt = @"Actúa como un extractor de datos de auditoría SOAT experto.
Tu único objetivo es analizar el contenido de liquidación de glosas y de devoluciones provisto, y extraer las facturas y sus valores. 
Solo extrae las facturas si existen glosas vigentes/devoluciones cuyo valor objetado sea mayor a 0.
Ignora detalles innecesarios. DEBES generar un resultado MÍNIMO Y ESTRICTO en la siguiente estructura JSON sin agregar NINGÚN texto adicional, formato Markdown ni explicaciones:
{
  ""facturas"": [
    {
      ""codigo_factura"": ""FEL12345"",
      ""total_valor_factura"": 1000.0,
      ""hoja_inicio"": 1,
      ""hoja_fin"": 1,
      ""empresa_objecion"": ""Nombre Empresa"",
      ""glosas"": [
        {
          ""tipo_objecion"": ""GL"",
          ""valor_objetado"": 500.0,
          ""motivo"": ""Motivo de glosa"",
          ""motivos"": ""Detalles"",
          ""codigo_item_fac"": ""Item01"",
          ""codigo_detalle_obje"": ""Obje01""
        }
      ]
    }
  ]
}";

        var payload = new
        {
            model = model,
            messages = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = $"Texto extraido del PDF a procesar:\n\n{pdfText}" }
            },
            temperature = 0.0,
            response_format = new { type = "json_object" }
        };

        var jsonPayload = JsonSerializer.Serialize(payload);
        int maxRetries = 5;
        int delayMs = 3000;

        for (int i = 0; i < maxRetries; i++)
        {
            using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
            var response = await httpClient.PostAsync("https://api.openai.com/v1/chat/completions", content);

            if (response.IsSuccessStatusCode)
            {
                var responseString = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(responseString);
                var messageContent = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
                return messageContent ?? string.Empty;
            }

            var err = await response.Content.ReadAsStringAsync();
            bool isRateLimit = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests || err.Contains("rate_limit_exceeded");

            if (isRateLimit && i < maxRetries - 1)
            {
                int waitMs = delayMs * (int)Math.Pow(2, i);
                var match = System.Text.RegularExpressions.Regex.Match(err, @"try again in\s+([\d\.]+)(ms|s)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    if (double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double val))
                    {
                        var unit = match.Groups[2].Value.ToLower();
                        waitMs = (int)(unit == "s" ? val * 1000 : val);
                        waitMs += 1500;
                    }
                }
                _logger.LogWarning("Límite de tasa de OpenAI alcanzado (429). Reintentando en {Wait} ms (Intento {Intento} de {Max}). Detalle: {Err}", waitMs, i + 1, maxRetries, err);
                await Task.Delay(waitMs);
            }
            else
            {
                throw new Exception($"Error de OpenAI: {response.StatusCode} - {err}");
            }
        }

        throw new Exception("Límite de reintentos excedido para la API de OpenAI.");
    }

    private string CleanAndOptimizeText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var cleanLines = new List<string>();

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            
            // Omitir líneas de separadores largos
            if (trimmed.Length > 5 && trimmed.All(c => c == '-' || c == '=' || c == '_' || c == '*' || c == '.'))
                continue;

            // Reducir espacios múltiples
            trimmed = System.Text.RegularExpressions.Regex.Replace(trimmed, @"\s+", " ");
            cleanLines.Add(trimmed);
        }

        var result = string.Join("\n", cleanLines);

        // Si supera 60k caracteres (~20k tokens), truncamos preservando inicio y fin
        if (result.Length > 60000)
        {
            _logger.LogWarning("El texto extraído del PDF es muy grande ({Original} chars). Comprimiendo...", result.Length);
            var halfLimit = 30000;
            var headerPart = result.Substring(0, halfLimit);
            var footerPart = result.Substring(result.Length - halfLimit);
            result = $"{headerPart}\n\n[... TEXTO INTERMEDIO OMITIDO POR TAMAÑO DE LÍMITE DE TASA ...]\n\n{footerPart}";
        }

        return result;
    }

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
            _logger.LogWarning(ex, "Error extrayendo texto del PDF localmente: {File}", pdfPath);
        }
        return text.ToString();
    }

    private async Task DeleteFileFromOpenAIAsync(string fileId)
    {
        try
        {
            var apiKey = _configuration["OpenAISettings:ApiKey"];
            var deleteHttpClient = _httpClientFactory.CreateClient();
            deleteHttpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            
            var response = await deleteHttpClient.DeleteAsync($"https://api.openai.com/v1/files/{fileId}");
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("Cleanup: El archivo {FileId} fue eliminado de OpenAI.", fileId);
            }
            else
            {
                _logger.LogWarning("Cleanup: Fetch a DELETE de OpenAI retornó {Status}.", response.StatusCode);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cleanup: Excepción intentando eliminar el archivo {FileId} de OpenAI.", fileId);
        }
    }
}
