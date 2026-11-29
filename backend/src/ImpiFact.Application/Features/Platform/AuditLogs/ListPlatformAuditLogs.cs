using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Platform;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Common;

namespace ImpiFact.Application.Features.Platform.AuditLogs;

/// <summary>
/// <c>GET /api/v1/platform/audit-logs</c>: el visor de auditoría de la plataforma (fase 7b, T3), del registro más
/// reciente al más viejo, página por página. Cruza todas las empresas: operación de plataforma.
/// </summary>
public sealed record ListPlatformAuditLogsQuery : ICompanyOptional
{
    /// <summary>NIT de la empresa, sin dígito de verificación.</summary>
    public string? CompanyNit { get; init; }

    /// <summary>Acción exacta (por ejemplo <c>company.updated</c>), sin distinguir mayúsculas.</summary>
    public string? Action { get; init; }

    /// <summary>Tipo de entidad exacto, sin distinguir mayúsculas.</summary>
    public string? EntityType { get; init; }

    /// <summary>Uno de los nombres de <see cref="AuditActorTypes.Names"/>.</summary>
    public string? ActorType { get; init; }

    /// <summary>Primer día incluido, <c>yyyy-MM-dd</c> del calendario de Colombia.</summary>
    public string? From { get; init; }

    /// <summary>Último día incluido.</summary>
    public string? To { get; init; }

    /// <summary>El <c>next_cursor</c> de la página anterior.</summary>
    public string? Cursor { get; init; }

    /// <summary>Registros por página; 20 si no se indica, máximo 100.</summary>
    public int? Limit { get; init; }
}

/// <summary>Una página del visor de auditoría.</summary>
public sealed record PlatformAuditLogListResponse
{
    [JsonPropertyName("items")]
    public IReadOnlyList<PlatformAuditLogItem> Items { get; init; } = [];

    /// <summary>Cursor de la página siguiente; nulo si no hay más.</summary>
    [JsonPropertyName("next_cursor")]
    public string? NextCursor { get; init; }
}

/// <summary>Un registro de auditoría con su empresa; <c>changes</c> llega con los secretos enmascarados.</summary>
public sealed record PlatformAuditLogItem
{
    [JsonPropertyName("id")]
    public long Id { get; init; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Empresa del registro; nula si no es de una empresa (por ejemplo, una operación de la plataforma).</summary>
    [JsonPropertyName("company_id")]
    public Guid? CompanyId { get; init; }

    /// <summary>Razón social; nula si no hay empresa o ya no existe.</summary>
    [JsonPropertyName("company_name")]
    public string? CompanyName { get; init; }

    [JsonPropertyName("company_nit")]
    public string? CompanyNit { get; init; }

    [JsonPropertyName("company_dv")]
    public string? CompanyDv { get; init; }

    /// <summary>Quién hizo el cambio: <c>anonymous</c>, <c>user</c>, <c>api_key</c>, <c>platform</c> o <c>system</c>.</summary>
    [JsonPropertyName("actor_type")]
    public string ActorType { get; init; } = "";

    /// <summary>Usuario o API key que hizo el cambio; nulo para el sistema.</summary>
    [JsonPropertyName("actor_id")]
    public Guid? ActorId { get; init; }

    [JsonPropertyName("action")]
    public string Action { get; init; } = "";

    [JsonPropertyName("entity_type")]
    public string EntityType { get; init; } = "";

    [JsonPropertyName("entity_id")]
    public string? EntityId { get; init; }

    /// <summary>Id de correlación de la solicitud (cabecera <c>X-Correlation-Id</c>).</summary>
    [JsonPropertyName("correlation_id")]
    public string? CorrelationId { get; init; }

    [JsonPropertyName("ip")]
    public string? Ip { get; init; }

    [JsonPropertyName("user_agent")]
    public string? UserAgent { get; init; }

    /// <summary>Cambios guardados, con el valor de toda propiedad sensible cambiado por <c>***</c>; nulo si no hay.</summary>
    [JsonPropertyName("changes")]
    public JsonObject? Changes { get; init; }
}

/// <summary>Nombre en la API de cada tipo de actor de <c>audit_logs.actor_type</c>.</summary>
internal static class AuditActorTypes
{
    public static readonly IReadOnlyDictionary<ActorKind, string> Names = new Dictionary<ActorKind, string>
    {
        [ActorKind.Anonymous] = "anonymous",
        [ActorKind.User] = "user",
        [ActorKind.ApiKey] = "api_key",
        [ActorKind.Platform] = "platform",
        [ActorKind.System] = "system",
    };

    /// <summary>El tipo con ese nombre (sí distingue mayúsculas); nulo si el texto no es un tipo.</summary>
    public static ActorKind? Parse(string? name) =>
        Names.Where(entry => entry.Value == name).Select(entry => (ActorKind?)entry.Key).FirstOrDefault();

    /// <summary>El nombre del tipo; un valor que no está en la lista sale como su número, para no perder el registro.</summary>
    public static string NameOf(ActorKind kind) =>
        Names.TryGetValue(kind, out var name) ? name : ((short)kind).ToString(CultureInfo.InvariantCulture);
}

internal sealed class ListPlatformAuditLogsValidator : AbstractValidator<ListPlatformAuditLogsQuery>
{
    public const int DefaultLimit = 20;

    public const int MaxLimit = 100;

    /// <summary>Largo de <c>action</c> y <c>entity_type</c> en <c>audit_logs</c>.</summary>
    public const int MaxTextLength = 100;

    public const int MaxNitLength = 20;

    public ListPlatformAuditLogsValidator()
    {
        RuleFor(query => query.Limit)
            .GreaterThanOrEqualTo(1).WithMessage("El campo limit debe ser como mínimo 1.")
            .LessThanOrEqualTo(MaxLimit).WithMessage($"El campo limit debe ser como máximo {MaxLimit}.")
            .OverridePropertyName("limit");
        RuleFor(query => query.Cursor)
            .Must(cursor => cursor is null || AuditLogCursor.TryDecode(cursor, out _)).WithMessage("cursor es inválido.")
            .OverridePropertyName("cursor");
        RuleFor(query => query.CompanyNit)
            .Must(nit => Blank(nit) || nit!.Trim().Length <= MaxNitLength)
            .WithMessage($"company_nit no debe ser mayor que {MaxNitLength} caracteres.")
            .DependentRules(() => RuleFor(query => query.CompanyNit)
                .Must(nit => Blank(nit) || nit!.Trim().All(char.IsAsciiDigit)).WithMessage("company_nit es inválido.")
                .OverridePropertyName("company_nit"))
            .OverridePropertyName("company_nit");
        Text(query => query.Action, "action");
        Text(query => query.EntityType, "entity_type");
        RuleFor(query => query.ActorType)
            .Must(type => string.IsNullOrEmpty(type) || AuditActorTypes.Parse(type) is not null).WithMessage("actor_type es inválido.")
            .OverridePropertyName("actor_type");
        RuleFor(query => query.From)
            .Must(value => Blank(value) || ColombiaDay.TryParse(value, out _)).WithMessage("from no es una fecha válida.")
            .OverridePropertyName("from");
        RuleFor(query => query.To)
            .Must(value => Blank(value) || ColombiaDay.TryParse(value, out _)).WithMessage("to no es una fecha válida.")
            .OverridePropertyName("to");
        RuleFor(query => query)
            .Must(query => !ColombiaDay.TryParse(query.From, out var from) || !ColombiaDay.TryParse(query.To, out var to) || from <= to)
            .WithMessage("to debe ser una fecha posterior o igual a from.")
            .OverridePropertyName("to");
    }

    public static bool Blank(string? value) => string.IsNullOrWhiteSpace(value);

    /// <summary>
    /// Un filtro de texto: hasta el largo de su columna y sin caracteres de control (un U+0000 haría fallar el parámetro
    /// en PostgreSQL).
    /// </summary>
    private void Text(System.Linq.Expressions.Expression<Func<ListPlatformAuditLogsQuery, string?>> property, string name) =>
        RuleFor(property)
            .Must(value => Blank(value) || value!.Trim().Length <= MaxTextLength)
            .WithMessage($"{name} no debe ser mayor que {MaxTextLength} caracteres.")
            .DependentRules(() => RuleFor(property)
                .Must(value => value is null || !value.Any(char.IsControl)).WithMessage($"{name} es inválido.")
                .OverridePropertyName(name))
            .OverridePropertyName(name);
}

/// <summary>
/// Pide una fila más de las que muestra para saber si hay página siguiente. Las políticas de la API ya exigen
/// <c>platform:*</c> sin empresa; aquí se confirma otra vez, por si una credencial de empresa llegara hasta el caso de
/// uso: el visor cruza todas las empresas.
/// </summary>
internal sealed class ListPlatformAuditLogsHandler(IPlatformAuditLogReads reads, ITenantContext tenant)
    : IHandler<ListPlatformAuditLogsQuery, PlatformAuditLogListResponse>
{
    /// <summary>Respuesta 403 para quien no es la plataforma.</summary>
    public static readonly Error PlatformOnly =
        new("platform.forbidden", "Solo la plataforma puede ver los registros de auditoría.", ErrorType.Forbidden);

    public async Task<Result<PlatformAuditLogListResponse>> HandleAsync(ListPlatformAuditLogsQuery request, CancellationToken ct)
    {
        if (!IsPlatform(tenant))
        {
            return PlatformOnly;
        }

        var limit = request.Limit ?? ListPlatformAuditLogsValidator.DefaultLimit;
        long? before = AuditLogCursor.TryDecode(request.Cursor, out var id) ? id : null;
        DateTimeOffset? from = ColombiaDay.TryParse(request.From, out var fromDay) ? ColombiaDay.StartOf(fromDay) : null;
        DateTimeOffset? until = ColombiaDay.TryParse(request.To, out var toDay) ? ColombiaDay.StartOf(toDay.AddDays(1)) : null;
        var filter = new PlatformAuditLogFilter(
            Trimmed(request.CompanyNit), Trimmed(request.Action), Trimmed(request.EntityType), AuditActorTypes.Parse(request.ActorType),
            from, until, before, limit + 1);
        var rows = await reads.ListAsync(filter, ct);
        var page = rows.Take(limit).ToList();
        return new PlatformAuditLogListResponse
        {
            Items = page.Select(row => new PlatformAuditLogItem
            {
                Id = row.Id,
                CreatedAt = row.CreatedAt,
                CompanyId = row.CompanyId,
                CompanyName = row.CompanyName,
                CompanyNit = row.CompanyNit,
                CompanyDv = row.CompanyDv,
                ActorType = AuditActorTypes.NameOf(row.ActorType),
                ActorId = row.ActorId,
                Action = row.Action,
                EntityType = row.EntityType,
                EntityId = row.EntityId,
                CorrelationId = row.CorrelationId,
                Ip = row.Ip,
                UserAgent = row.UserAgent,
                Changes = AuditChangesMask.Mask(row.Changes),
            }).ToList(),
            NextCursor = rows.Count > limit && page.Count > 0 ? AuditLogCursor.Encode(page[^1].Id) : null,
        };
    }

    /// <summary>La plataforma: su API key, el sistema o un usuario con <c>platform:*</c>, siempre sin empresa.</summary>
    public static bool IsPlatform(ITenantContext tenant) =>
        tenant.CompanyId is null
        && (tenant.Actor is ActorType.Platform or ActorType.System
            || (tenant.Actor == ActorType.User && tenant.Scopes.Contains(ApiScopes.Platform)));

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// Cursor del visor: el id del último registro de la página, en texto y Base64 apto para URL. La página siguiente trae
/// los ids menores, sin OFFSET: los registros nuevos que lleguen mientras tanto no corren las páginas. Para el cliente
/// es un texto opaco.
/// </summary>
internal static class AuditLogCursor
{
    private const int MaxLength = 64;

    public static string Encode(long id) =>
        Base64Url.EncodeToString(Encoding.ASCII.GetBytes(id.ToString(CultureInfo.InvariantCulture)));

    public static bool TryDecode(string? cursor, out long id)
    {
        id = 0;
        return !string.IsNullOrEmpty(cursor)
            && cursor.Length <= MaxLength
            && Base64Url.IsValid(cursor)
            && long.TryParse(Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor)), NumberStyles.None, CultureInfo.InvariantCulture, out id)
            && id > 0;
    }
}

/// <summary>
/// Días del calendario de Colombia (UTC-5 todo el año, sin horario de verano) para el rango de fechas: el día va de su
/// inicio en Colombia al inicio del día siguiente, en UTC.
/// </summary>
internal static class ColombiaDay
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-5);

    /// <summary>
    /// Lee una fecha <c>yyyy-MM-dd</c>. El último día del calendario (9999-12-31) no se acepta porque el rango termina al
    /// inicio del día siguiente.
    /// </summary>
    public static bool TryParse(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        && date < DateOnly.MaxValue;

    /// <summary>Instante UTC en que empieza el día en Colombia (las 05:00 UTC).</summary>
    public static DateTimeOffset StartOf(DateOnly day) => new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), Offset).ToUniversalTime();
}
