using ImpiFact.Domain.Companies;

namespace ImpiFact.Application.Abstractions.Companies;

/// <summary>
/// Respaldos de la empresa y su programación (<c>company_backups</c> y <c>company_backup_schedules</c>; fase 7b, T7). Las
/// filas que devuelve quedan rastreadas: el caso de uso las cambia en memoria y el decorador de transacción (o el handler
/// del Worker) guarda al final.
/// </summary>
/// <remarks>
/// Los métodos con <c>companyId</c> buscan solo en esa empresa, también cuando quien llama es la plataforma o el Worker.
/// Los que no lo reciben recorren todas las empresas y solo los usan las tareas programadas.
/// </remarks>
public interface ICompanyBackups
{
    /// <summary>El respaldo de la empresa con ese id; nulo si no existe o es de otra empresa.</summary>
    Task<CompanyBackup?> FindAsync(Guid companyId, Guid backupId, CancellationToken ct);

    /// <summary>Si la empresa tiene un respaldo pendiente o en proceso.</summary>
    Task<bool> HasActiveAsync(Guid companyId, CancellationToken ct);

    /// <summary>Los respaldos más recientes de la empresa, del más nuevo al más viejo.</summary>
    Task<IReadOnlyList<CompanyBackup>> ListRecentAsync(Guid companyId, int limit, CancellationToken ct);

    /// <summary>La programación de la empresa; nula si nunca se programó ni se pidió un respaldo.</summary>
    Task<CompanyBackupSchedule?> GetScheduleAsync(Guid companyId, CancellationToken ct);

    /// <summary>Programaciones encendidas de todas las empresas cuyo próximo respaldo ya toca, de la más atrasada a la menos.</summary>
    Task<IReadOnlyList<CompanyBackupSchedule>> ListDueSchedulesAsync(DateTimeOffset now, int limit, CancellationToken ct);

    /// <summary>Los respaldos listos (con archivo) de todas las empresas, para la limpieza diaria.</summary>
    Task<IReadOnlyList<CompanyBackup>> ListReadyAsync(CancellationToken ct);

    /// <summary>Agrega una fila nueva; se inserta al guardar.</summary>
    void Add<TEntity>(TEntity entity)
        where TEntity : class;

    /// <summary>
    /// Marca la fila de programación como cambiada aunque ningún valor cambie, para que el guardado compare y suba su
    /// <c>row_version</c>. Es el candado de «un solo respaldo pendiente»: de dos solicitudes simultáneas, una choca (409).
    /// </summary>
    void MarkRequested(CompanyBackupSchedule schedule);

    /// <summary>
    /// Olvida los cambios sin guardar del ámbito. Lo usan las tareas que recorren varias empresas después de un guardado
    /// fallido, para que la empresa siguiente no vuelva a intentar los cambios de la anterior.
    /// </summary>
    void Discard();
}
