using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Middleware;
using VetClinic.Web.Models;
using VetClinic.Web.Services;

namespace VetClinic.Web.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly AuthService _auth;

    public AuthController(AuthService auth)
    {
        _auth = auth;
    }

    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var result = await _auth.LoginAsync(request, ct);
        return Ok(result);
    }

    [HttpGet("me")]
    public ActionResult<UserSessionContext> Me()
    {
        return Ok(HttpContext.GetRequiredSession());
    }

    [HttpPost("ping")]
    public ActionResult Ping()
    {
        var session = HttpContext.GetRequiredSession();
        return Ok(new { ok = true, sessionId = session.SessionId, serverUtc = DateTime.UtcNow });
    }

    [HttpPost("logout")]
    public async Task<ActionResult> Logout(CancellationToken ct)
    {
        var session = HttpContext.GetRequiredSession();
        await _auth.LogoutAsync(session, isTimeout: false, ct);
        return Ok(new { message = "Sesión cerrada correctamente." });
    }

    [HttpPost("timeout")]
    public async Task<ActionResult> Timeout(CancellationToken ct)
    {
        var session = HttpContext.GetRequiredSession();
        await _auth.LogoutAsync(session, isTimeout: true, ct);
        return Ok(new { message = "Sesión cerrada por inactividad." });
    }
}
