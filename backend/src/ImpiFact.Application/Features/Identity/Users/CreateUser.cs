using System.Text.Json.Serialization;
using FluentValidation;
using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Auditing;
using ImpiFact.Application.Abstractions.Handlers;
using ImpiFact.Application.Abstractions.Identity;
using ImpiFact.Application.Abstractions.Results;
using ImpiFact.Domain.Identity;

namespace ImpiFact.Application.Features.Identity.Users;

/// <summary>
/// Crea un usuario del panel. El <c>owner</c> de una empresa crea usuarios de su empresa con cualquier rol de personal
/// (<c>owner</c>, <c>admin</c>, <c>seller</c>, <c>accountant</c> o <c>billing_assistant</c>); su <c>admin</c>, con
/// cualquiera menos <c>owner</c> (fase 7b). La plataforma crea administradores de plataforma (<c>platform_admin</c>, sin
/// empresa) y, indicando <paramref name="CompanyId"/>, el primer dueño o cualquier otro usuario de personal de una
/// empresa (sin esto nadie podría crear al primer dueño de una empresa nueva).
/// </summary>
public sealed record CreateUserCommand(string Email, string Password, string Name, string? Phone, string Role, Guid? CompanyId = null)
    : ICommand, ICompanyOptional
{
    /// <summary>No incluye la contraseña, para que un registro accidental del objeto no la filtre.</summary>
    public override string ToString() => $"CreateUserCommand {{ Role = {Role} }}";
}

public sealed record CreatedUser(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("company_id")] Guid? CompanyId);

internal sealed class CreateUserValidator : AbstractValidator<CreateUserCommand>
{
    private static readonly string[] KnownRoles =
        [RoleNames.PlatformAdmin, RoleNames.Reseller, RoleNames.Owner, RoleNames.Seller, RoleNames.Customer, RoleNames.Admin,
            RoleNames.Accountant, RoleNames.BillingAssistant];

    public CreateUserValidator()
    {
        RuleFor(command => command.Email)
            .NotEmpty().WithMessage("El correo es obligatorio.")
            .MaximumLength(255).WithMessage("El correo admite hasta 255 caracteres.")
            .EmailAddress().WithMessage("El correo no es válido.")
            .OverridePropertyName("email");
        RuleFor(command => command.Password)
            .NewPassword()
            .OverridePropertyName("password");
        RuleFor(command => command.Name)
            .NotEmpty().WithMessage("El nombre es obligatorio.")
            .MaximumLength(255).WithMessage("El nombre admite hasta 255 caracteres.")
            .OverridePropertyName("name");
        RuleFor(command => command.Phone)
            .MaximumLength(30).WithMessage("El teléfono admite hasta 30 caracteres.")
            .OverridePropertyName("phone");
        RuleFor(command => command.Role)
            .Must(role => KnownRoles.Contains(role)).WithMessage("El rol «{PropertyValue}» no existe.")
            .OverridePropertyName("role");
    }
}

/// <summary>
/// Confirma en la base que quien crea el usuario sea <c>owner</c> o <c>admin</c> de la empresa activa, o actúe por la
/// plataforma; las API keys de empresa no crean usuarios. Un <c>admin</c> no crea dueños (<c>user.role_not_allowed</c>). El correo se guarda normalizado y no puede repetirse.
/// </summary>
/// <remarks>
/// Auditoría (fase 7b, S3.4): queda el correo, el nombre, el teléfono y el rol, nunca la contraseña ni su resumen. El
/// parámetro <paramref name="audit"/> es opcional solo para las pruebas que arman el caso de uso a mano.
/// </remarks>
internal sealed class CreateUserHandler(ITenantContext tenant, IUserStore users, IPasswordHasher hasher, IAuditTrail? audit = null)
    : IHandler<CreateUserCommand, CreatedUser>
{
    private static readonly string[] CompanyRoles = CompanyUserRules.StaffRoles;

    public async Task<Result<CreatedUser>> HandleAsync(CreateUserCommand request, CancellationToken ct)
    {
        IReadOnlyList<string> platformRoles;
        CompanyMembership? membership;
        if (tenant.CompanyId is { } companyId)
        {
            // Una credencial de empresa solo crea usuarios de su propia empresa.
            if (request.CompanyId is { } requested && requested != companyId)
            {
                return IdentityErrors.Forbidden;
            }

            if (await IdentityAccess.CompanyManagerRoleAsync(tenant, users, ct) is not { } managerRole)
            {
                return IdentityErrors.Forbidden;
            }

            if (!CompanyRoles.Contains(request.Role) || (managerRole != RoleNames.Owner && request.Role == RoleNames.Owner))
            {
                return IdentityErrors.RoleNotAllowed;
            }

            platformRoles = [];
            membership = new CompanyMembership(companyId, request.Role);
        }
        else
        {
            if (!await IdentityAccess.IsPlatformAsync(tenant, users, ct))
            {
                return IdentityErrors.Forbidden;
            }

            if (request.CompanyId is { } targetCompany)
            {
                if (!CompanyRoles.Contains(request.Role))
                {
                    return IdentityErrors.RoleNotAllowed;
                }

                if (!await users.CompanyExistsAsync(targetCompany, ct))
                {
                    return IdentityErrors.CompanyNotFound;
                }

                platformRoles = [];
                membership = new CompanyMembership(targetCompany, request.Role);
            }
            else
            {
                if (request.Role != RoleNames.PlatformAdmin)
                {
                    return IdentityErrors.RoleNotAllowed;
                }

                platformRoles = [RoleNames.PlatformAdmin];
                membership = null;
            }
        }

        var email = IdentityAccess.NormalizeEmail(request.Email);
        if (await users.EmailExistsAsync(email, ct))
        {
            return IdentityErrors.EmailTaken;
        }

        var id = Guid.CreateVersion7();
        var name = request.Name.Trim();
        await users.AddAsync(new NewUser(id, email, hasher.Hash(request.Password), name, request.Phone, platformRoles, membership), ct);
        audit?.Record(new AuditEntry(
            AuditActions.UserCreated, AuditEntityTypes.User, id.ToString(), membership?.CompanyId, AuditChanges.Of(new Dictionary<string, object?>
            {
                ["email"] = email,
                ["name"] = name,
                ["phone"] = request.Phone,
                ["role"] = request.Role,
            })));
        return new CreatedUser(id, email, name, request.Role, membership?.CompanyId);
    }
}
