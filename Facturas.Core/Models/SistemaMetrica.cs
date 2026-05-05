using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("sistema_metricas")]
public class SistemaMetrica
{
    [Key]
    public string Clave { get; set; } = string.Empty; // Ej: "TotalInputTokens", "TotalOutputTokens"
    public long Valor { get; set; }
    public DateTime UltimaActualizacion { get; set; }
}
