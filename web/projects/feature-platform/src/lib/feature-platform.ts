/*
 * Punto de entrada perezoso del feature: `platform.routes.ts` lo carga con `import('./feature-platform')`, así todo
 * lo de aquí queda en un solo chunk llamado `feature-platform` (el nombre de su presupuesto en `angular.json`).
 */
export { NewCompanyPage } from './pages/new-company.page';
export { PlatformAuditLogsPage } from './pages/platform-audit-logs.page';
export { PlatformCompaniesPage } from './pages/platform-companies.page';
export { PlatformMonitoringPage } from './pages/platform-monitoring.page';
export { PlanCompaniesPage } from './pages/plan-companies.page';
export { PlatformPlansPage } from './pages/platform-plans.page';
