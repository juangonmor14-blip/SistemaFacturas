using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("sistema_metricas")]
public class SistemaMetrica
{
    [Key]
    [Column("clave")]
    public string Clave { get; set; } = string.Empty; // Ej: "TotalInputTokens", "TotalOutputTokens"
    
    [Column("valor")]
    public long Valor { get; set; }
    
    [Column("ultima_actualizacion")]
    public DateTime UltimaActualizacion { get; set; }
}
