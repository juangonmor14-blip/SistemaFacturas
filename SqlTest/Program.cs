using System;
using Npgsql;
using Microsoft.Data.SqlClient;

namespace SqlTest
{
    class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("=======================================================");
            Console.WriteLine("   DIAGNÓSTICO DUAL - JARB Sistema de Facturas V2.4   ");
            Console.WriteLine("=======================================================\n");

            // ─── 1. POSTGRESQL: Últimas facturas procesadas por la IA ───────────
            Console.WriteLine("📦 [PostgreSQL - crolas] Últimas facturas procesadas:");
            Console.WriteLine("-------------------------------------------------------");
            try
            {
                string pgConn = "Host=localhost;Database=crolas;Username=dofranne;Password=carlospi29203";
                using var conn = new NpgsqlConnection(pgConn);
                conn.Open();

                using var cmd = new NpgsqlCommand(@"
                    SELECT codigo_factura, empresa_objecion, total_valor_factura, 
                           valor_total_glosado, estado_auditoria, fecha_creacion
                    FROM facturas_glosa 
                    ORDER BY fecha_creacion DESC 
                    LIMIT 5;", conn);
                using var reader = cmd.ExecuteReader();

                bool found = false;
                while (reader.Read())
                {
                    found = true;
                    Console.WriteLine($"  Factura : {reader[0]}");
                    Console.WriteLine($"  EPS     : {reader[1]}");
                    Console.WriteLine($"  Facturado: ${reader[2]:N0}  |  Glosado: ${reader[3]:N0}");
                    Console.WriteLine($"  Auditoría: {reader[4]}  |  Fecha: {reader[5]}");
                    Console.WriteLine("  ---");
                }
                if (!found) Console.WriteLine("  (Sin facturas procesadas aún)");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ❌ Error PostgreSQL: {ex.Message}");
            }

            // ─── 2. SQL SERVER: Últimas objeciones en el ERP ─────────────────
            Console.WriteLine("\n🏦 [SQL Server - jarb] Últimas inserciones en T_Objeciones_EF y T_Objeciones_Detalle_EF:");
            Console.WriteLine("-------------------------------------------------------");
            try
            {
                string sqlConn = "Server=SERVIDORJARB\\JARBSQLSERVER;Database=jarb;User Id=Historia;Password=Historia1;TrustServerCertificate=true;Encrypt=false;";
                using var conn = new SqlConnection(sqlConn);
                conn.Open();

                using var cmd = new SqlCommand(@"
                    SELECT TOP 1
                        o.Id, o.Valor_Objecion, o.UsuCrea, o.FechaCrea,
                        d.IdFactura, d.Valor_Facturado, d.Valor_Glosado, d.TipoObjecion
                    FROM T_Objeciones_EF o
                    JOIN T_Objeciones_Detalle_EF d ON o.Id = d.IdObjecion
                    ORDER BY o.FechaCrea DESC;", conn);
                
                using var reader = cmd.ExecuteReader();

                if (reader.Read())
                {
                    Console.WriteLine($"  ID Objeción        : {reader[0]}");
                    Console.WriteLine($"  Valor Objeción     : ${Convert.ToDecimal(reader[1]):N2}");
                    Console.WriteLine($"  Usuario Creador    : {reader[2]}");
                    Console.WriteLine($"  Fecha Creación     : {reader[3]}");
                    Console.WriteLine($"  ID Factura (SQL)   : {reader[4]}");
                    Console.WriteLine($"  Valor Facturado    : ${Convert.ToDecimal(reader[5]):N2}");
                    Console.WriteLine($"  Valor Glosado      : ${Convert.ToDecimal(reader[6]):N2}");
                    Console.WriteLine($"  Tipo Objeción      : {reader[7]}");
                }
                else
                {
                    Console.WriteLine("  No se encontraron registros.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  ❌ Error SQL Server: {ex.Message}");
            }

            Console.WriteLine("\n=======================================================");
            Console.WriteLine("   Diagnóstico completado.");
            Console.WriteLine("=======================================================");
        }
    }
}
