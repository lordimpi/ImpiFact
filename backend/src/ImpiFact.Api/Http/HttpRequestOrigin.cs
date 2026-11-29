using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Infrastructure.Identity;
using Microsoft.Net.Http.Headers;

namespace ImpiFact.Api.Http;

/// <summary>
/// De dónde llega la solicitud HTTP, para el rastro de auditoría: la correlación que fijó <see cref="CorrelationIdMiddleware"/>
/// (queda como <see cref="HttpContext.TraceIdentifier"/>), la IP de la conexión (ya resuelta por <c>ForwardedHeaders</c>
/// detrás de los proxies de confianza, la misma que guarda el inicio de sesión), el <c>User-Agent</c> y la API key con que se
/// autenticó (claim <see cref="IdentityClaimTypes.ApiKeyId"/>).
/// </summary>
internal sealed class HttpRequestOrigin(IHttpContextAccessor accessor) : IRequestOrigin
{
    public string? CorrelationId => accessor.HttpContext?.TraceIdentifier;

    public string? Ip => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent =>
        accessor.HttpContext?.Request.Headers[HeaderNames.UserAgent] is { Count: > 0 } agent ? agent.ToString() : null;

    public Guid? ApiKeyId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(IdentityClaimTypes.ApiKeyId)?.Value, out var id) ? id : null;
}
