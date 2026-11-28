/*
 * Lo que `core` usa del cliente generado, tomado de `api/src/shell.ts` y no del barril `@impifact/api`.
 *
 * `core` está en el paquete inicial y esbuild mete en él todo archivo que alcance por sus `import`: importar el barril
 * (que reexporta todas las funciones generadas) metía en el inicial cada función que usara algún feature perezoso.
 * Los archivos de `core` importan de aquí; los features siguen usando el barril. Una regla de ESLint
 * (`eslint.config.js`) impide importar el barril desde `core`.
 *
 * The names are listed one by one instead of `export *`: the type bundler of ng-packagr turns `export *` from another
 * package into a namespace it never declares, and the feature libraries built against `dist/core` then fail to compile.
 * Keep this list in step with `api/src/shell.ts`.
 */
export {
  Api,
  ApiConfiguration,
  listCatalog,
  listMyCompanies,
  listNotifications,
  login,
  logout,
  markAllNotificationsRead,
  markNotificationRead,
  provideApiRootUrl,
  refreshSession,
} from '@impifact/api/shell';
export type {
  CatalogItemResponse,
  CatalogListResponse,
  ListCatalog$Params,
  MyCompany,
  NotificationResponse,
  PanelSessionTokens,
} from '@impifact/api/shell';
