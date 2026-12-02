using Microsoft.EntityFrameworkCore;
using MonitorApp.Api.Contracts;
using MonitorApp.Core.Domain;
using MonitorApp.Infrastructure.Data;

namespace MonitorApp.Api.Endpoints;

public static class ClientEndpoints
{
    public static void MapClientEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/clients");

        g.MapGet("/", async (AppDbContext db) =>
            await db.Clients.OrderBy(c => c.Name)
                .Select(c => new ClientDto(c.Id, c.Name, c.Contact, c.Notes, c.Monitors.Count))
                .ToListAsync());

        g.MapPost("/", async (ClientRequest req, AppDbContext db) =>
        {
            if (Validate(req) is { } invalid) return invalid;
            var name = req.Name.Trim();
            if (await db.Clients.AnyAsync(c => c.Name == name)) return Results.Conflict(new { error = "Ya existe un cliente con ese nombre" });
            var client = new Client { Name = name, Contact = req.Contact, Notes = req.Notes };
            db.Clients.Add(client);
            await db.SaveChangesAsync();
            return Results.Created($"/api/clients/{client.Id}", new ClientDto(client.Id, client.Name, client.Contact, client.Notes, 0));
        });

        g.MapPut("/{id:guid}", async (Guid id, ClientRequest req, AppDbContext db) =>
        {
            if (Validate(req) is { } invalid) return invalid;
            var client = await db.Clients.FindAsync(id);
            if (client is null) return Results.NotFound();
            var name = req.Name.Trim();
            if (await db.Clients.AnyAsync(c => c.Name == name && c.Id != id)) return Results.Conflict(new { error = "Ya existe un cliente con ese nombre" });
            (client.Name, client.Contact, client.Notes) = (name, req.Contact, req.Notes);
            await db.SaveChangesAsync();
            var count = await db.Monitors.CountAsync(m => m.ClientId == id);
            return Results.Ok(new ClientDto(client.Id, client.Name, client.Contact, client.Notes, count));
        });

        g.MapDelete("/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var client = await db.Clients.FindAsync(id);
            if (client is null) return Results.NotFound();
            if (await db.Monitors.AnyAsync(m => m.ClientId == id))
                return Results.Conflict(new { error = "El cliente tiene monitores; elimínalos primero" });
            db.Clients.Remove(client);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    private static IResult? Validate(ClientRequest req)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(req.Name)) errors["name"] = ["El nombre es obligatorio"];
        else if (req.Name.Trim().Length > 200) errors["name"] = ["Máximo 200 caracteres"];
        if (req.Contact?.Length > 300) errors["contact"] = ["Máximo 300 caracteres"];
        if (req.Notes?.Length > 4000) errors["notes"] = ["Máximo 4000 caracteres"];
        return errors.Count > 0 ? Results.ValidationProblem(errors) : null;
    }
}
