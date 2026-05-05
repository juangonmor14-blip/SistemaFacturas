using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("correosglosas")]
public class CorreoGlosa
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("id")]
    public int Id { get; set; }

    [Column("correo")]
    [StringLength(200)]
    public string Correo { get; set; } = null!;

    [Column("aseguradora")]
    [StringLength(100)]
    public string? Aseguradora { get; set; }

    [Column("estado")]
    [StringLength(20)]
    public string Estado { get; set; } = "Habilitado";

    [Column("tipocorreo")]
    [StringLength(50)]
    public string? TipoCorreo { get; set; }

    [Column("observaciones")]
    public string? Observaciones { get; set; }

    [Column("fecharegistro")]
    public DateTime FechaRegistro { get; set; } = DateTime.UtcNow;

    [Column("idapb")]
    public int? IdApb { get; set; }

    [Column("etiqueta_correo")]
    public string? EtiquetaCorreo { get; set; }
}
