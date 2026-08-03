using System;
using Npgsql;

namespace SqlTest
{
    class Program
    {
        static void Main(string[] args)
        {
            var connStr = "Host=localhost;Port=5432;Database=crolas;Username=postgres;Password=postgres";
            Console.WriteLine("Proyecto SqlTest — Utilidad de pruebas locales.");
            Console.WriteLine("Para probar conexión a base de datos PostgreSQL local:");
            try
            {
                using var conn = new NpgsqlConnection(connStr);
                conn.Open();
                Console.WriteLine("Conexión exitosa a PostgreSQL local.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Nota: No se pudo conectar a PostgreSQL local (se esperaba en localhost:5432): {ex.Message}");
            }
        }
    }
}
