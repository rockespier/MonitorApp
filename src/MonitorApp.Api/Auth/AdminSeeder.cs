using Microsoft.AspNetCore.Identity;

namespace MonitorApp.Api.Auth;

public static class AdminSeeder
{
    /// Si no hay usuarios, crea el admin con Admin:Email / Admin:Password.
    public static async Task SeedAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if (users.Users.Any()) return;

        var email = config["Admin:Email"];
        var password = config["Admin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("No hay usuarios y falta Admin:Email/Admin:Password; nadie podrá iniciar sesión");
            return;
        }

        var result = await users.CreateAsync(new IdentityUser { UserName = email, Email = email, EmailConfirmed = true }, password);
        if (!result.Succeeded)
            throw new InvalidOperationException("No se pudo crear el admin: " + string.Join("; ", result.Errors.Select(e => e.Description)));
        logger.LogInformation("Usuario admin {Email} creado", email);
    }
}
