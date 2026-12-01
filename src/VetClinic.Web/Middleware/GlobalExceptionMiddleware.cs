using System.Net;
using System.Text.Json;
using MongoDB.Driver;
using Npgsql;

namespace VetClinic.Web.Middleware;

public sealed class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(context, ex);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception ex)
    {
        var (statusCode, message) = ex switch
        {
            ArgumentException argEx => (HttpStatusCode.BadRequest, argEx.Message),
            InvalidOperationException invEx => (HttpStatusCode.Conflict, invEx.Message),
            ForbiddenAccessException forbEx => (HttpStatusCode.Forbidden, forbEx.Message),
            UnauthorizedAccessException authEx => (HttpStatusCode.Unauthorized, authEx.Message),
            KeyNotFoundException notFoundEx => (HttpStatusCode.NotFound, notFoundEx.Message),
            PostgresException pgEx when pgEx.SqlState == "23505" =>
                (HttpStatusCode.Conflict, "Ya existe un registro duplicado en PostgreSQL con esos datos."),
            PostgresException pgEx when pgEx.SqlState == "23503" =>
                (HttpStatusCode.BadRequest, "Referencia inválida en PostgreSQL. Verifique los datos relacionados."),
            NpgsqlException =>
                (HttpStatusCode.ServiceUnavailable, "Error de comunicación con la base de datos PostgreSQL. Intente nuevamente."),
            MongoWriteException mwEx when mwEx.WriteError?.Category == ServerErrorCategory.DuplicateKey =>
                (HttpStatusCode.Conflict, "El expediente clínico ya existe en MongoDB Atlas."),
            MongoException =>
                (HttpStatusCode.ServiceUnavailable, "Error de comunicación con MongoDB Atlas. Intente nuevamente."),
            _ => (HttpStatusCode.InternalServerError, "Ocurrió un error interno al procesar la solicitud.")
        };

        if (statusCode == HttpStatusCode.InternalServerError || statusCode == HttpStatusCode.ServiceUnavailable)
        {
            _logger.LogError(ex, "Error controlado en {Path}", context.Request.Path);
        }
        else
        {
            _logger.LogWarning("Validación/regla de negocio en {Path}: {Message}", context.Request.Path, message);
        }

        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";

        var payload = JsonSerializer.Serialize(new { error = message });
        await context.Response.WriteAsync(payload);
    }
}
