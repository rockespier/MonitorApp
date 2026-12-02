using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using MonitorApp.Api.Contracts;

namespace MonitorApp.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth");

        g.MapPost("/login", async (LoginRequest req, SignInManager<IdentityUser> signIn) =>
        {
            var result = await signIn.PasswordSignInAsync(req.Email ?? "", req.Password ?? "", isPersistent: true, lockoutOnFailure: true);
            return result.Succeeded ? Results.Ok(new MeDto(req.Email!)) : Results.Unauthorized();
        }).AllowAnonymous();

        g.MapPost("/logout", async (SignInManager<IdentityUser> signIn) =>
        {
            await signIn.SignOutAsync();
            return Results.NoContent();
        });

        g.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new MeDto(user.Identity!.Name!)));
    }
}
