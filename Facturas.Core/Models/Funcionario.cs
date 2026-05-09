using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("T_Funcionarios")]
public class T_Funcionario
{
    [Key]
    [Column("Cod_Funcionario")]
    public string Cod_Funcionario { get; set; } = string.Empty;

    [Column("Usuario")]
    public string Usuario { get; set; } = string.Empty;

    [Column("Activo")]
    public string Activo { get; set; } = string.Empty;
}
