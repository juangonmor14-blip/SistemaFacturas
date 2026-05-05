using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("T_Objeciones_Detalle_EF")]
public class T_Objeciones_Detalle_EF
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("Id", TypeName = "numeric")]
    public int Id { get; set; }

    [Column("IdObjecion", TypeName = "numeric")]
    public int IdObjecion { get; set; }

    [Column("IdFactura", TypeName = "numeric")]
    public int IdFactura { get; set; }

    [Column("Valor_Facturado", TypeName = "numeric")]
    public decimal Valor_Facturado { get; set; }

    [Column("Valor_Glosado", TypeName = "numeric")]
    public decimal Valor_Glosado { get; set; }

    [Column("TipoObjecion")]
    [StringLength(2)]
    public string? TipoObjecion { get; set; }

    [Column("Valor_Aceptado", TypeName = "numeric")]
    public decimal? Valor_Aceptado { get; set; }

    [Column("Valor_Apagar", TypeName = "numeric")]
    public decimal? Valor_Apagar { get; set; }

    [Column("UsuCrea")]
    [StringLength(128)]
    public string? UsuCrea { get; set; }

    [Column("FechaCrea")]
    public DateTime FechaCrea { get; set; }
}
