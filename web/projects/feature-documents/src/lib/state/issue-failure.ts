import { AppError } from '@impifact/core';

/**
 * Error de la emisión que la página muestra junto al botón: el mensaje del Api, los errores por campo y, cuando la
 * empresa no tiene la resolución del tipo de documento, el enlace a Empresa › Resoluciones.
 */
export interface IssueFailure {
  message: string;
  details: string[];
  /** Ruta de las resoluciones de la empresa activa; nula si el error no es de resolución o la persona no la configura. */
  resolutionsLink?: string[] | null;
}

/**
 * Campo donde el Api avisa que el tipo de documento no tiene una resolución que sirva en el ambiente actual («La
 * resolución no está configurada.» y, después, cuál falta). Las páginas fijan `type_document_id`, así que un error en
 * ese campo siempre es de la resolución.
 */
const RESOLUTION_FIELD = 'type_document_id';

/** Lo que se necesita de la sesión: la empresa activa y si la persona configura la empresa (dueño o administrador). */
export interface ResolutionsAccess {
  companyId(): string | null;
  hasRole(...roles: string[]): boolean;
}

/** Arma el error de la emisión; con un error de resolución agrega el enlace a las resoluciones de la empresa. */
export function issueFailure(error: AppError, session: ResolutionsAccess): IssueFailure {
  const companyId = session.companyId();
  const missingResolution = (error.fieldErrors[RESOLUTION_FIELD] ?? []).length > 0;
  return {
    message: error.message,
    details: Object.values(error.fieldErrors).flat(),
    resolutionsLink:
      missingResolution && companyId && session.hasRole('owner', 'admin')
        ? ['/empresas', companyId, 'resoluciones']
        : null,
  };
}
