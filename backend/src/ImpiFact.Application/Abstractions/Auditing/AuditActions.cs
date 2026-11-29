namespace ImpiFact.Application.Abstractions.Auditing;

/// <summary>
/// Nombres de las acciones del rastro de auditoría (<c>audit_logs.action</c>; fase 7b, S3.4). Son estables: el visor de
/// la plataforma filtra por ellos y el panel les pone su etiqueta en español, así que un nombre nunca se cambia ni se
/// reutiliza. Van en minúsculas, con un punto entre el módulo y la acción y guiones bajos entre palabras.
/// </summary>
public static class AuditActions
{
    /// <summary>Inicio de sesión del panel con la contraseña correcta.</summary>
    public const string LoginSucceeded = "auth.login_succeeded";

    /// <summary>
    /// Inicio de sesión rechazado de un usuario que existe (contraseña equivocada, usuario inactivo o bloqueado). Un
    /// correo que no es de nadie no deja registro. Nunca lleva la contraseña.
    /// </summary>
    public const string LoginFailed = "auth.login_failed";

    /// <summary>Cierre de sesión del panel que cerró una sesión abierta.</summary>
    public const string Logout = "auth.logout";

    /// <summary>Contraseña nueva fijada con el enlace del correo de recuperación.</summary>
    public const string PasswordReset = "auth.password_reset";

    /// <summary>La plataforma creó una empresa (con su primera API key).</summary>
    public const string CompanyCreated = "company.created";

    /// <summary>Cambiaron los datos de la empresa (razón social, correo, dirección, catálogos, responsabilidades).</summary>
    public const string CompanyUpdated = "company.updated";

    /// <summary>Cambió el software ante la DIAN de una o varias familias; del PIN solo queda <c>pin_changed</c>.</summary>
    public const string CompanySoftwareUpdated = "company.software_updated";

    /// <summary>Se subió un certificado digital; queda el sujeto, el emisor y la vigencia, nunca el archivo ni su clave.</summary>
    public const string CompanyCertificateUploaded = "company.certificate_uploaded";

    /// <summary>
    /// Cambió el servidor de correo propio (SMTP) de la empresa: quedan los campos que cambiaron (servidor, puerto, usuario,
    /// cifrado, remitente) y, si llegó una contraseña, solo <c>password_changed</c>, nunca la contraseña.
    /// </summary>
    public const string CompanyMailSettingsUpdated = "company.mail_settings_updated";

    /// <summary>Se subió el logo de la empresa; queda el tipo de imagen y su tamaño en bytes, nunca el archivo.</summary>
    public const string CompanyLogoUpdated = "company.logo_updated";

    /// <summary>Se creó una resolución de numeración.</summary>
    public const string CompanyResolutionCreated = "company.resolution_created";

    /// <summary>Cambió una resolución de numeración (sus datos o el próximo número).</summary>
    public const string CompanyResolutionUpdated = "company.resolution_updated";

    /// <summary>Una familia de documentos pasó a producción.</summary>
    public const string CompanyProductionSwitched = "company.production_switched";

    /// <summary>Cambió el ambiente de una familia sin pasar a producción (por ejemplo, de vuelta a habilitación).</summary>
    public const string CompanyEnvironmentChanged = "company.environment_changed";

    /// <summary>La plataforma desactivó la empresa.</summary>
    public const string CompanyDeactivated = "company.deactivated";

    /// <summary>La plataforma reactivó la empresa.</summary>
    public const string CompanyReactivated = "company.reactivated";

    /// <summary>Se creó un usuario del panel.</summary>
    public const string UserCreated = "user.created";

    /// <summary>Cambió el rol de un usuario en una empresa.</summary>
    public const string UserRoleChanged = "user.role_changed";

    /// <summary>Se desactivó la pertenencia de un usuario a una empresa.</summary>
    public const string UserDeactivated = "user.deactivated";

    /// <summary>Se reactivó la pertenencia de un usuario a una empresa.</summary>
    public const string UserReactivated = "user.reactivated";

    /// <summary>Se creó una API key; nunca queda su texto ni su resumen.</summary>
    public const string ApiKeyCreated = "api_key.created";

    /// <summary>Se revocó una API key.</summary>
    public const string ApiKeyRevoked = "api_key.revoked";

    /// <summary>Se creó un plan.</summary>
    public const string PlanCreated = "plan.created";

    /// <summary>Cambió un plan (nombre, periodo, estado, observaciones o cantidades).</summary>
    public const string PlanUpdated = "plan.updated";

    /// <summary>Se asignó (o renovó) el plan de una empresa.</summary>
    public const string PlanAssigned = "plan.assigned";

    /// <summary>
    /// Se pidió un respaldo de la empresa: a mano (la empresa o la plataforma) o por su programación (el sistema). Queda el
    /// tipo (<c>manual</c> o <c>scheduled</c>).
    /// </summary>
    public const string CompanyBackupRequested = "company.backup_requested";

    /// <summary>Se descargó el ZIP de un respaldo de la empresa.</summary>
    public const string CompanyBackupDownloaded = "company.backup_downloaded";

    /// <summary>Todas las acciones, para las pruebas y la documentación.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        LoginSucceeded, LoginFailed, Logout, PasswordReset, CompanyCreated, CompanyUpdated, CompanySoftwareUpdated,
        CompanyCertificateUploaded, CompanyMailSettingsUpdated, CompanyLogoUpdated, CompanyResolutionCreated, CompanyResolutionUpdated, CompanyProductionSwitched,
        CompanyEnvironmentChanged, CompanyDeactivated, CompanyReactivated, UserCreated, UserRoleChanged, UserDeactivated,
        UserReactivated, ApiKeyCreated, ApiKeyRevoked, PlanCreated, PlanUpdated, PlanAssigned, CompanyBackupRequested,
        CompanyBackupDownloaded,
    ];
}

/// <summary>Tipos de entidad del rastro de auditoría (<c>audit_logs.entity_type</c>), estables como las acciones.</summary>
public static class AuditEntityTypes
{
    public const string User = "user";

    public const string Company = "company";

    /// <summary>El software de la empresa ante la DIAN; el id de la entidad es el de la empresa.</summary>
    public const string Software = "software";

    public const string Certificate = "certificate";

    public const string Resolution = "resolution";

    /// <summary>El ambiente de las familias de la empresa; el id de la entidad es el de la empresa.</summary>
    public const string Environment = "environment";

    /// <summary>El servidor de correo propio de la empresa; el id de la entidad es el de la empresa.</summary>
    public const string MailSettings = "mail_settings";

    /// <summary>El logo de la empresa; el id de la entidad es el de la empresa.</summary>
    public const string Logo = "logo";

    public const string ApiKey = "api_key";

    public const string Plan = "plan";

    /// <summary>Un respaldo de la empresa (fase 7b, T7).</summary>
    public const string Backup = "backup";
}
