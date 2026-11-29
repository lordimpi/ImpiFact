using ImpiFact.Domain.Identity;

namespace ImpiFact.Infrastructure.Persistence.Seeding;

/// <summary>
/// Semilla de plataforma (Modelo de datos detallado, sección 9): los roles, con llaves fijas para que la migración y
/// el código usen siempre los mismos valores. Los cinco primeros vienen del esquema inicial; administrador, contador y
/// auxiliar de facturación, de la migración <c>AddStaffRoles</c> (fase 7b). Los tipos de ambiente vienen del catálogo
/// <c>type_environments</c>. No hay planes base: el modelo no define sus nombres ni cuotas.
/// </summary>
internal static class PlatformSeed
{
    public static readonly Guid PlatformAdminRoleId = new("0193a000-0000-7000-8000-000000000001");

    public static readonly Guid ResellerRoleId = new("0193a000-0000-7000-8000-000000000002");

    public static readonly Guid OwnerRoleId = new("0193a000-0000-7000-8000-000000000003");

    public static readonly Guid SellerRoleId = new("0193a000-0000-7000-8000-000000000004");

    public static readonly Guid CustomerRoleId = new("0193a000-0000-7000-8000-000000000005");

    public static readonly Guid AdminRoleId = new("0193a000-0000-7000-8000-000000000006");

    public static readonly Guid AccountantRoleId = new("0193a000-0000-7000-8000-000000000007");

    public static readonly Guid BillingAssistantRoleId = new("0193a000-0000-7000-8000-000000000008");

    public static IReadOnlyList<Role> Roles { get; } =
    [
        new() { Id = PlatformAdminRoleId, Name = RoleNames.PlatformAdmin },
        new() { Id = ResellerRoleId, Name = RoleNames.Reseller },
        new() { Id = OwnerRoleId, Name = RoleNames.Owner },
        new() { Id = SellerRoleId, Name = RoleNames.Seller },
        new() { Id = CustomerRoleId, Name = RoleNames.Customer },
        new() { Id = AdminRoleId, Name = RoleNames.Admin },
        new() { Id = AccountantRoleId, Name = RoleNames.Accountant },
        new() { Id = BillingAssistantRoleId, Name = RoleNames.BillingAssistant },
    ];

    /// <summary>
    /// Roles de personal de una empresa (<c>user_companies</c>), del que más puede al que menos: si un usuario tiene
    /// varios en la misma empresa, el primero de esta lista es el que se muestra. El rol <c>customer</c> del portal no
    /// es personal.
    /// </summary>
    public static IReadOnlyList<(Guid Id, string Name)> StaffRoles { get; } =
    [
        (OwnerRoleId, RoleNames.Owner),
        (AdminRoleId, RoleNames.Admin),
        (SellerRoleId, RoleNames.Seller),
        (BillingAssistantRoleId, RoleNames.BillingAssistant),
        (AccountantRoleId, RoleNames.Accountant),
    ];
}
