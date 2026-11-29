using ImpiFact.Application.Abstractions.Results;

namespace ImpiFact.Application.Features.Identity;

/// <summary>Errores esperados de los casos de uso de Identity, con mensajes en español para quien usa la API.</summary>
public static class IdentityErrors
{
    /// <summary>
    /// El mismo error para un correo que no existe, una contraseña equivocada o un usuario inactivo o bloqueado: así
    /// la respuesta no revela qué correos tienen cuenta.
    /// </summary>
    public static readonly Error InvalidCredentials =
        new("identity.invalid_credentials", "El correo o la contraseña no son correctos.", ErrorType.Unauthorized);

    /// <summary>El mismo error para un token de renovación inexistente, vencido, revocado o de un usuario inactivo.</summary>
    public static readonly Error InvalidRefreshToken =
        new("identity.invalid_refresh_token", "El token de renovación no es válido o ya venció.", ErrorType.Unauthorized);

    /// <summary>
    /// El mismo error para un token de restablecimiento de contraseña desconocido, vencido, ya usado o revocado, o de un
    /// usuario inactivo: no dice cuál de los casos es.
    /// </summary>
    public static readonly Error InvalidResetToken = new(
        "identity.invalid_reset_token",
        "El enlace para restablecer la contraseña no es válido o ya venció. Solicite uno nuevo.",
        ErrorType.Validation);

    public static readonly Error CompanyNotAllowed =
        new("identity.company_not_allowed", "El usuario no pertenece a esa empresa.", ErrorType.Forbidden);

    /// <summary>The user belongs to the company, but the platform deactivated it: nobody works in it until it is reactivated.</summary>
    public static readonly Error CompanyInactive = new(
        "identity.company_inactive",
        "La empresa está desactivada: la plataforma la desactivó y nadie puede trabajar en ella hasta que la reactive.",
        ErrorType.Forbidden);

    public static readonly Error Forbidden =
        new("identity.forbidden", "La credencial no tiene permiso para esta operación.", ErrorType.Forbidden);

    public static readonly Error ApiKeyNotFound =
        new("api_key.not_found", "La API key no existe.", ErrorType.NotFound);

    public static readonly Error ApiKeyScopeNotAllowed =
        new("api_key.scope_not_allowed", "La credencial no puede crear una API key con esos alcances.", ErrorType.Forbidden);

    public static readonly Error EmailTaken =
        new("user.email_taken", "Ya existe un usuario con ese correo.", ErrorType.Conflict);

    public static readonly Error CompanyNotFound =
        new("user.company_not_found", "La empresa indicada no existe.", ErrorType.NotFound);

    public static readonly Error RoleNotAllowed =
        new("user.role_not_allowed", "La credencial no puede crear usuarios con ese rol.", ErrorType.Forbidden);

    /// <summary>
    /// Another company's NIT, a NIT that does not exist, or a credential that is not the owner of the company: the
    /// same code and message as the company routes (<c>company.forbidden</c>), so the answer never reveals whether the
    /// company exists.
    /// </summary>
    public static readonly Error ForeignCompany =
        new("company.forbidden", "No tiene permiso sobre la empresa indicada.", ErrorType.Forbidden);

    /// <summary>The same error for a user that does not exist and for one that is not staff of the company.</summary>
    public static readonly Error UserNotFound =
        new("user.not_found", "El usuario no existe en la empresa.", ErrorType.NotFound);

    public static readonly Error CannotDeactivateSelf =
        new("user.cannot_deactivate_self", "No puede desactivar su propio usuario en la empresa.", ErrorType.Validation);

    public static readonly Error CannotRemoveOwnOwnerRole =
        new("user.cannot_remove_own_owner_role", "No puede quitarse a sí mismo el rol de dueño.", ErrorType.Validation);

    /// <summary>
    /// An administrator (<c>admin</c>) tried to create, change or deactivate an owner, or to give the owner role: only an
    /// owner or the platform manage owners (phase 7b, S5.1).
    /// </summary>
    public static readonly Error OwnerOnly = new(
        "user.owner_only", "Solo un dueño de la empresa puede crear, cambiar o desactivar dueños, o dar el rol de dueño.", ErrorType.Forbidden);

    /// <summary>An administrator tried to change their own role in the company (phase 7b, S5.1).</summary>
    public static readonly Error CannotChangeOwnRole =
        new("user.cannot_change_own_role", "No puede cambiar su propio rol en la empresa.", ErrorType.Validation);

    public static readonly Error LastOwner =
        new("user.last_owner", "La empresa debe conservar al menos un dueño activo.", ErrorType.Validation);
}
