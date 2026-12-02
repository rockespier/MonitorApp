using Microsoft.EntityFrameworkCore;
using MonitorApp.Infrastructure.Data;
using Npgsql;

namespace MonitorApp.Tests.Support;

/// Crea una BD única por instancia a partir de MONITORAPP_TEST_DB, aplica migraciones y la borra al final.
public sealed class TestDatabase : IAsyncLifetime
{
    public const string EnvVar = "MONITORAPP_TEST_DB";

    public string ConnectionString { get; }
    private readonly string _adminConnectionString;
    private readonly string _dbName = $"monitorapp_test_{Guid.NewGuid():N}";

    public TestDatabase()
    {
        var baseCs = Environment.GetEnvironmentVariable(EnvVar)
                     ?? (OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable(EnvVar, EnvironmentVariableTarget.User) : null)
                     ?? throw new InvalidOperationException(
                         $"Falta la variable de entorno {EnvVar} (cadena de conexión a un Postgres con permiso CREATEDB).");
        _adminConnectionString = new NpgsqlConnectionStringBuilder(baseCs) { Pooling = false }.ConnectionString;
        ConnectionString = new NpgsqlConnectionStringBuilder(baseCs) { Database = _dbName, Pooling = false }.ConnectionString;
    }

    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        await using var ctx = CreateContext();
        await ctx.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_adminConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_dbName}\" WITH (FORCE)", conn);
        // FORCE no puede terminar un worker de autovacuum (42501) si el rol no es superusuario: reintentar
        for (var attempt = 1; ; attempt++)
        {
            try { await cmd.ExecuteNonQueryAsync(); return; }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege && attempt < 10)
            {
                await Task.Delay(500);
            }
        }
    }
}
