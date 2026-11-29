using System.Text.Json.Nodes;
using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Results;

namespace ImpiFact.Application.Features.Identity.Sessions;

/// <summary>
/// Inicio de sesión del panel con correo y contraseña (Arquitectura detallada, secciones 3 y 9.2). No exige
/// empresa: el usuario todavía no eligió ninguna.
/// </summary>
/// <param name="CompanyId">Empresa con la que quiere trabajar; opcional.</param>
/// <param name="ClientIp">IP (Internet Protocol) de origen, que se guarda con el token de renovación.</param>
/// <param name="UserAgent">Navegador o cliente que hace la solicitud, que se guarda con el token de renovación.</param>
public sealed record LoginCommand(string Email, string Password, Guid? CompanyId, string? ClientIp, string? UserAgent)
    : ICommand, ICompanyOptional
{
    /// <summary>No incluye la contraseña, para que un registro accidental del objeto no la filtre.</summary>
    public override string ToString() => $"LoginCommand {{ CompanyId = {CompanyId} }}";
}

internal sealed class LoginValidator : AbstractValidator<LoginCommand>
{
    public LoginValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty().WithMessage("El correo es obligatorio.")
            .MaximumLength(255).WithMessage("El correo admite hasta 255 caracteres.")
            .OverridePropertyName("email");
        RuleFor(command => command.Password)
            .NotEmpty().WithMessage("La contraseña es obligatoria.")
            .MaximumLength(256).WithMessage("La contraseña admite hasta 256 caracteres.")
            .OverridePropertyName("password");
    }
}

/// <summary>
/// Verifica la contraseña (también cuando el correo no existe, contra un resumen de relleno, para que la respuesta
/// tarde lo mismo) y responde el mismo error ante un correo desconocido, una contraseña equivocada o un usuario
/// inactivo o bloqueado. Si el resumen usa parámetros viejos, lo guarda de nuevo con los actuales.
/// </summary>
/// <remarks>
/// Auditoría (fase 7b, S3.4): el inicio exitoso queda en la transacción, con el usuario como actor y la empresa elegida.
/// El rechazo de un usuario que existe queda aparte (<see cref="IAuditTrail.RecordDetached"/>), porque el comando
/// falla y se revierte, con el motivo y sin la contraseña; un correo que no es de nadie no deja registro. El parámetro
/// <paramref name="audit"/> es opcional solo para las pruebas que arman el caso de uso a mano: la inyección de
/// dependencias siempre lo da.
/// </remarks>
internal sealed class LoginHandler(
    IUserStore users,
    IPasswordHasher hasher,
    IClock clock,
    IAccessTokenIssuer accessTokens,
    IRefreshTokenFactory refreshTokens,
    IRefreshTokenStore refreshStore,
    IAuditTrail? audit = null) : IHandler<LoginCommand, SessionTokens>
{
    private readonly SessionIssuer _sessions = new(users, accessTokens, refreshTokens, refreshStore);

    public async Task<Result<SessionTokens>> HandleAsync(LoginCommand request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(IdentityAccess.NormalizeEmail(request.Email), ct);
        var check = hasher.Verify(user?.PasswordHash, request.Password);
        var now = clock.UtcNow;
        if (user is null)
        {
            return IdentityErrors.InvalidCredentials;
        }

        if (FailureReason(user, check, now) is { } reason)
        {
            audit?.RecordDetached(new AuditEntry(
                AuditActions.LoginFailed, AuditEntityTypes.User, user.Id.ToString(), CompanyId: null, new JsonObject { ["reason"] = reason }));
            return IdentityErrors.InvalidCredentials;
        }

        if (check == PasswordCheck.SuccessRehashNeeded)
        {
            await users.UpdatePasswordHashAsync(user.Id, hasher.Hash(request.Password), ct);
        }

        var session = await _sessions.IssueAsync(user, request.CompanyId, request.ClientIp, request.UserAgent, replaces: null, now, ct);
        if (session.IsSuccess)
        {
            audit?.Record(new AuditEntry(AuditActions.LoginSucceeded, AuditEntityTypes.User, user.Id.ToString(), session.Value.CompanyId)
            {
                Actor = new AuditActor(ActorType.User, user.Id),
            });
        }

        return session;
    }

    /// <summary>Por qué se rechaza a un usuario que existe; nulo si puede entrar.</summary>
    private static string? FailureReason(UserAccount user, PasswordCheck check, DateTimeOffset now) =>
        check == PasswordCheck.Failed ? "invalid_password"
        : !user.IsActive ? "inactive"
        : user.LockoutEnd > now ? "locked_out"
        : null;
}
