/*
 * Lazy entry point of the company backups page (phase 7b, T7): `companies.routes.ts` loads it with
 * `import('./feature-company-backups')`, so the page gets its own chunk and the configuration screens are not
 * downloaded to see the backups.
 */
export { CompanyBackupsPage } from './pages/company-backups.page';
