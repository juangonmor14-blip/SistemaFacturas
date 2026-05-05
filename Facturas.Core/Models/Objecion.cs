using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("T_Objeciones_EF")]
public class T_Objeciones_EF
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("Id", TypeName = "numeric")]
    public int Id { get; set; }

    [Column("IdApb", TypeName = "numeric")]
    public int IdApb { get; set; }

    [Column("Valor_Objecion", TypeName = "numeric")]
    public decimal Valor_Objecion { get; set; }

    [Column("IdEstado", TypeName = "numeric")]
    public int IdEstado { get; set; }

    [Column("UsuCrea")]
    [StringLength(128)]
    public string? UsuCrea { get; set; }

    [Column("FechaCrea")]
    public DateTime FechaCrea { get; set; }

    [Column("Fuac")]
    public DateTime? Fuac { get; set; }

    [Column("FechaObjecion")]
    public DateTime? FechaObjecion { get; set; }

    [Column("UsuActual")]
    [StringLength(150)]
    public string? UsuActual { get; set; }
}
