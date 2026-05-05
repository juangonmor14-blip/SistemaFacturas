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

            // ─── 2. SQL SERVER: Objeciones insertadas en el ERP ─────────────────
            Console.WriteLine("\n🏦 [SQL Server - jarb] Últimas objeciones en T_Objeciones_EF:");
            Console.WriteLine("-------------------------------------------------------");
            try
            {
                string sqlConn = "Server=SERVIDORJARB\\JARBSQLSERVER;Database=jarb;User Id=Historia;Password=Historia1;TrustServerCertificate=true;Encrypt=false;";
                using var conn = new SqlConnection(sqlConn);
                conn.Open();

                using var cmd = new SqlCommand(@"
                    SELECT 
                        COUNT(*) AS TotalObjeciones,
                        MIN(FechaObjecion) AS FechaMasAntigua,
                        MAX(FechaObjecion) AS FechaMasReciente,
                        SUM(Valor_Objecion) AS TotalValorGlosado
                    FROM T_Objeciones_EF;", conn);
                using var reader = cmd.ExecuteReader();

                if (reader.Read())
                {
                    Console.WriteLine($"  Total registros históricos : {reader[0]:N0}");
                    Console.WriteLine($"  Fecha más antigua          : {reader[1]}");
                    Console.WriteLine($"  Fecha más reciente         : {reader[2]}");
                    Console.WriteLine($"  Valor total acumulado      : ${reader[3]:N0}");
                }
                Console.WriteLine("\n  (Nota: Estos son datos históricos del ERP anterior)");
                bool found = true;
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
