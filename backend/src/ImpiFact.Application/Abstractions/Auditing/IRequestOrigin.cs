namespace ImpiFact.Application.Abstractions.Auditing;

/// <summary>
/// De dónde llega la solicitud, para el rastro de auditoría: la correlación, la IP, el navegador y la API key con que
/// se autenticó. La API lo lee de la solicitud HTTP; el Worker y el Migrator no tienen solicitud, así que todo queda
/// nulo.
/// </summary>
public interface IRequestOrigin
{
    /// <summary>Identificador de correlación de la solicitud (encabezado <c>X-Correlation-Id</c>).</summary>
    string? CorrelationId { get; }

    /// <summary>IP de origen, ya resuelta detrás de los proxies de confianza.</summary>
    string? Ip { get; }

    /// <summary>Navegador o cliente que hace la solicitud (encabezado <c>User-Agent</c>).</summary>
    string? UserAgent { get; }

    /// <summary>Fila de <c>api_keys</c> con que se autenticó la solicitud; nula con una sesión del panel o sin credenciales.</summary>
    Guid? ApiKeyId { get; }
}
