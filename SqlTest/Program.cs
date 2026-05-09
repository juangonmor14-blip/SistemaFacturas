using System;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.IO;

namespace SqlTest
{
    class Program
    {
        static void Main(string[] args)
        {
            var config = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile(@"c:\SistemaFacturas\ApiFacturas\appsettings.json", optional: false)
                .Build();

            string pgConn = config.GetConnectionString("DefaultConnection") ?? "";
            
            using var conn = new NpgsqlConnection(pgConn);
            conn.Open();
            
            Console.WriteLine("Buscando significado del código 9901 en la base de datos...");
            using var cmd = new NpgsqlCommand(@"
                SELECT DISTINCT codigo_detalle_obje, motivo 
                FROM motivos_glosa 
                WHERE codigo_detalle_obje LIKE '%9901%' 
                LIMIT 5", conn);
            
            using var r = cmd.ExecuteReader();
            bool found = false;
            while (r.Read())
            {
                found = true;
                Console.WriteLine($"- Código: {r[0]} | Motivo: {r[1]}");
            }
            
            if (!found) Console.WriteLine("No se encontraron registros con ese código en la tabla motivos_glosa.");
        }
    }
}
