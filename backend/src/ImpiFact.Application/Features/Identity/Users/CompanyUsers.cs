using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Identity;
using Microsoft.Extensions.Logging;

namespace ImpiFact.Application.Features.Identity.Users;

/// <summary>
/// <c>GET /api/v1/companies/{nit}/users</c>: the staff of the company (owners, administrators, sellers, accountants and
/// billing assistants).
/// </summary>
public sealed record ListCompanyUsersQuery(string Nit) : ICompanyOptional;

/// <summary>
/// <c>PATCH /api/v1/companies/{nit}/users/{userId}</c>: changes the staff role (see <see cref="CompanyUserRules.StaffRoles"/>)
/// and whether the membership in that company is active. A field left out keeps its value.
/// </summary>
public sealed record UpdateCompanyUserCommand(string Nit, Guid UserId, string? Role, bool? IsActive) : ICommand, ICompanyOptional;

public sealed record CompanyUserList([property: JsonPropertyName("items")] IReadOnlyList<CompanyUser> Items);

/// <summary>A user of the company as an owner or administrator sees it: never a password hash, token or security stamp.</summary>
public sealed record CompanyUser(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("phone")] string? Phone,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("is_active")] bool IsActive)
{
    internal static CompanyUser From(CompanyMember member) =>
        new(member.UserId, member.Email, member.Name, member.Phone, member.Role, member.IsActive);
}

internal sealed class UpdateCompanyUserValidator : AbstractValidator<UpdateCompanyUserCommand>
{
    public UpdateCompanyUserValidator()
    {
        RuleFor(command => command.Role)
            .Must(role => role is null || CompanyUserRules.StaffRoles.Contains(role))
            .WithMessage(CompanyUserRules.StaffRolesMessage)
            .OverridePropertyName("role");
        RuleFor(command => command)
            .Must(command => command.Role is not null || command.IsActive is not null)
            .WithMessage("Indique el rol (role), el estado (is_active) o ambos.")
            .OverridePropertyName("role");
    }
}

/// <summary>Rules of a membership change; pure, so the use case and its unit tests share them.</summary>
internal static class CompanyUserRules
{
    /// <summary>The staff roles of a company (phase 7b adds admin, accountant and billing assistant); never <c>customer</c>.</summary>
    public static readonly string[] StaffRoles =
        [RoleNames.Owner, RoleNames.Admin, RoleNames.Seller, RoleNames.Accountant, RoleNames.BillingAssistant];

    public const string StaffRolesMessage =
        "El rol debe ser «owner» (dueño), «admin» (administrador), «seller» (vendedor), «accountant» (contador) o " +
        "«billing_assistant» (auxiliar de facturación).";

    /// <param name="actingUserId">The panel user making the change; <see langword="null"/> for the platform key (company API keys never get here).</param>
    /// <param name="target">The membership as it is now.</param>
    /// <param name="activeOwners">Active owners of the company now, <paramref name="target"/> included.</param>
    /// <param name="managesOwners">
    /// Whether the caller may manage owners: an owner or the platform. An administrator (<c>admin</c>) may not change or
    /// deactivate an owner, give the owner role or change their own role.
    /// </param>
    /// <returns>The broken rule, or <see langword="null"/> if the change is allowed.</returns>
    public static Error? Check(Guid? actingUserId, CompanyMember target, string role, bool isActive, int activeOwners, bool managesOwners = true)
    {
        if (actingUserId == target.UserId)
        {
            if (target.IsActive && !isActive)
            {
                return IdentityErrors.CannotDeactivateSelf;
            }

            if (target.Role == RoleNames.Owner && role != RoleNames.Owner)
            {
                return IdentityErrors.CannotRemoveOwnOwnerRole;
            }

            if (!managesOwners && role != target.Role)
            {
                return IdentityErrors.CannotChangeOwnRole;
            }
        }

        if (!managesOwners && (target.Role == RoleNames.Owner || role == RoleNames.Owner))
        {
            return IdentityErrors.OwnerOnly;
        }

        var wasActiveOwner = target is { IsActive: true, Role: RoleNames.Owner };
        var staysActiveOwner = isActive && role == RoleNames.Owner;
        return wasActiveOwner && !staysActiveOwner && activeOwners <= 1 ? IdentityErrors.LastOwner : null;
    }

    /// <summary>The audit rows of an allowed change: one per kind of change that really happened, none if nothing changed.</summary>
    public static IEnumerable<AuditEntry> AuditEntries(Guid companyId, CompanyMember target, string role, bool isActive)
    {
        var userId = target.UserId.ToString();
        if (role != target.Role)
        {
            yield return new AuditEntry(
                AuditActions.UserRoleChanged, AuditEntityTypes.User, userId, companyId, new JsonObject { ["role"] = role });
        }

        if (isActive != target.IsActive)
        {
            yield return new AuditEntry(
                isActive ? AuditActions.UserReactivated : AuditActions.UserDeactivated,
                AuditEntityTypes.User,
                userId,
                companyId,
                new JsonObject { ["is_active"] = isActive });
        }
    }
}

/// <summary>
/// Decides on which company a request for its users acts, following the company routes: with a company credential the
/// <c>{nit}</c> must be that company's and the caller must be a panel session of one of its active owners or
/// administrators (checked in the database); otherwise the answer is <see cref="IdentityErrors.ForeignCompany"/>, the
/// same whether the NIT exists or not. A company API key always gets that answer, whatever its scopes: API keys are for integrations and never
/// manage people (decision of 21-nov). Acting for the platform (platform key or <c>platform_admin</c> without an active
/// company) any company can be named, and an unknown NIT is <see cref="IdentityErrors.CompanyNotFound"/>.
/// </summary>
internal static class CompanyUserAccess
{
    public static async Task<Result<CompanyUserScope>> ResolveAsync(
        ITenantContext tenant, IUserStore users, IUserCompanyReads companies, ICompanyMemberStore members, string nit, CancellationToken ct)
    {
        if (tenant.CompanyId is { } companyId)
        {
            var own = await companies.ByIdAsync(companyId, ct);
            if (own is null || !string.Equals(own.Nit, nit, StringComparison.Ordinal))
            {
                return IdentityErrors.ForeignCompany;
            }

            // CompanyManagerRoleAsync is null for anything but a panel session (ActorType.User): a company API key is refused here.
            return await IdentityAccess.CompanyManagerRoleAsync(tenant, users, ct) is { } role
                ? new CompanyUserScope(companyId, ManagesOwners: role == RoleNames.Owner)
                : IdentityErrors.ForeignCompany;
        }

        if (!await IdentityAccess.IsPlatformAsync(tenant, users, ct))
        {
            return IdentityErrors.Forbidden;
        }

        return await members.FindCompanyIdAsync(nit, ct) is { } target
            ? new CompanyUserScope(target, ManagesOwners: true)
            : IdentityErrors.CompanyNotFound;
    }
}

/// <summary>The company a request for its users acts on, and whether the caller may manage its owners (owner or platform).</summary>
internal sealed record CompanyUserScope(Guid CompanyId, bool ManagesOwners);

internal sealed class ListCompanyUsersHandler(
    ITenantContext tenant, IUserStore users, IUserCompanyReads companies, ICompanyMemberStore members)
    : IHandler<ListCompanyUsersQuery, CompanyUserList>
{
    public async Task<Result<CompanyUserList>> HandleAsync(ListCompanyUsersQuery request, CancellationToken ct)
    {
        var company = await CompanyUserAccess.ResolveAsync(tenant, users, companies, members, request.Nit, ct);
        if (!company.IsSuccess)
        {
            return company.Error;
        }

        var list = await members.ListAsync(company.Value.CompanyId, ct);
        return new CompanyUserList([.. list.Select(CompanyUser.From)]);
    }
}

/// <summary>
/// Applies <see cref="CompanyUserRules"/> as a fast path and saves the change; <see cref="ICompanyMemberStore.ChangeAsync"/>
/// decides the last-owner rule again on what it reads, so two owners removing each other at once never leave the company
/// without an active owner. Deactivating a membership revokes every refresh token of the user in the same unit of work
/// (<see cref="IRefreshTokenStore.RevokeAllActiveForUserWithChangesAsync"/>): if the change fails (409, last owner) no
/// session is closed. Refresh tokens do not record a company, so the user signs in again everywhere, but only this
/// membership is refused afterwards. Access tokens already issued keep working until they expire (15 minutes at most),
/// except for the operations that check the role in the database.
/// <para>
/// Audit (phase 7b, S3.4): one row per kind of change that really happened, <c>user.role_changed</c> with the new role
/// and <c>user.deactivated</c> or <c>user.reactivated</c>; a request that changes nothing records nothing. The
/// <paramref name="audit"/> parameter is optional only for the tests that build the use case by hand.
/// </para>
/// </summary>
internal sealed class UpdateCompanyUserHandler(
    ITenantContext tenant,
    IUserStore users,
    IUserCompanyReads companies,
    ICompanyMemberStore members,
    IRefreshTokenStore refreshTokens,
    IClock clock,
    ILogger<UpdateCompanyUserHandler> logger,
    IAuditTrail? audit = null) : IHandler<UpdateCompanyUserCommand, CompanyUser>
{
    public async Task<Result<CompanyUser>> HandleAsync(UpdateCompanyUserCommand request, CancellationToken ct)
    {
        var company = await CompanyUserAccess.ResolveAsync(tenant, users, companies, members, request.Nit, ct);
        if (!company.IsSuccess)
        {
            return company.Error;
        }

        var staff = await members.ListAsync(company.Value.CompanyId, ct);
        if (staff.FirstOrDefault(member => member.UserId == request.UserId) is not { } target)
        {
            return IdentityErrors.UserNotFound;
        }

        var role = request.Role ?? target.Role;
        var isActive = request.IsActive ?? target.IsActive;
        var actingUser = tenant.Actor == ActorType.User ? tenant.UserId : null;
        var activeOwners = staff.Count(member => member is { IsActive: true, Role: RoleNames.Owner });
        if (CompanyUserRules.Check(actingUser, target, role, isActive, activeOwners, company.Value.ManagesOwners) is { } broken)
        {
            return broken;
        }

        // The check above is the fast path; the store decides the last-owner rule again on what it reads now.
        switch (await members.ChangeAsync(company.Value.CompanyId, target.UserId, role, isActive, ct))
        {
            case CompanyMemberChange.NotFound:
                return IdentityErrors.UserNotFound;
            case CompanyMemberChange.LastOwner:
                return IdentityErrors.LastOwner;
        }

        if (target.IsActive && !isActive)
        {
            await refreshTokens.RevokeAllActiveForUserWithChangesAsync(target.UserId, clock.UtcNow, ct);
        }

        logger.LogInformation(
            "Membership of user {UserId} in company {CompanyId} set to role {Role}, active {IsActive}, by {Actor} {ActorUserId}.",
            target.UserId, company.Value.CompanyId, role, isActive, tenant.Actor, tenant.UserId);
        foreach (var entry in CompanyUserRules.AuditEntries(company.Value.CompanyId, target, role, isActive))
        {
            audit?.Record(entry);
        }

        return CompanyUser.From(target with { Role = role, IsActive = isActive });
    }
}
