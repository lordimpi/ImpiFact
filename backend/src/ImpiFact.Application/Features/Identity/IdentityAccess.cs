using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Domain.Identity;

namespace ImpiFact.Application.Features.Identity;

/// <summary>
/// Reglas de quién administra credenciales, compartidas por los casos de uso de Identity. Las políticas de la API ya
/// filtran por alcance; aquí se confirma contra la base, por si un token se emitió antes de que cambiaran los roles.
/// </summary>
internal static class IdentityAccess
{
    /// <summary>Correo como se guarda y se busca: sin espacios alrededor y en minúsculas.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    /// <summary>
    /// Actúa por la plataforma: una API key de plataforma, o un usuario del panel sin empresa activa que tiene el
    /// rol <c>platform_admin</c>.
    /// </summary>
    public static async Task<bool> IsPlatformAsync(ITenantContext tenant, IUserStore users, CancellationToken ct) =>
        tenant.Actor == ActorType.Platform
        || (tenant is { Actor: ActorType.User, CompanyId: null, UserId: { } userId }
            && (await users.GetRolesAsync(userId, ct)).PlatformRoles.Contains(RoleNames.PlatformAdmin));

    /// <summary>
    /// Un usuario del panel que administra la empresa activa: con el rol <c>owner</c> o, desde la fase 7b, <c>admin</c>.
    /// Los dos crean y revocan API keys y manejan los usuarios; qué no puede hacer el administrador con los dueños lo
    /// decide cada caso de uso con <see cref="CompanyManagerRoleAsync"/>.
    /// </summary>
    public static async Task<bool> IsCompanyManagerAsync(ITenantContext tenant, IUserStore users, CancellationToken ct) =>
        await CompanyManagerRoleAsync(tenant, users, ct) is not null;

    /// <returns>
    /// <c>owner</c> si el usuario del panel es dueño de la empresa activa (gana si también es administrador),
    /// <c>admin</c> si es su administrador, o <see langword="null"/> si no la administra o no es un usuario del panel.
    /// </returns>
    public static async Task<string?> CompanyManagerRoleAsync(ITenantContext tenant, IUserStore users, CancellationToken ct)
    {
        if (tenant is not { Actor: ActorType.User, CompanyId: { } companyId, UserId: { } userId })
        {
            return null;
        }

        var roles = (await users.GetRolesAsync(userId, ct)).RolesIn(companyId);
        return roles.Contains(RoleNames.Owner) ? RoleNames.Owner : roles.Contains(RoleNames.Admin) ? RoleNames.Admin : null;
    }
}
