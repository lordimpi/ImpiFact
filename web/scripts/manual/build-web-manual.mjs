// Genera el manual web desde «docs/manual/Manual de uso.md» en projects/app/public/manual/: el panel lo sirve en
// /manual/index.html, público (sin iniciar sesión), y el build de la aplicación lo copia como los demás archivos de
// public/. Sin dependencias nuevas: el Markdown se convierte con web-manual.mjs y el resultado se formatea con el
// Prettier del repositorio, para que `npm run lint` no lo marque.
//
// Uso, desde web/:
//   npm run manual:web          vuelve a generar la carpeta (la borra antes; nada en ella se edita a mano).
//   npm run manual:web:check    falla si la carpeta no es la que se generaría (integración continua).
//
// La carpeta generada va en el repositorio, como el PDF: la imagen del panel (Dockerfile.web) se construye solo con
// web/ y no ve docs/. Las páginas cargan theme.js, manual.js, search.js y manual.css (fuentes en web/manual/) y una
// copia de los design tokens del panel (projects/ui/src/styles/tokens.css).
import { mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import * as prettier from 'prettier';
import { buildManual, renderSite } from './web-manual.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const web = path.resolve(here, '..', '..');
const manualDir = path.resolve(web, '..', 'docs', 'manual');
const source = path.join(manualDir, 'Manual de uso.md');
const assets = path.join(web, 'manual');
const tokens = path.join(web, 'projects', 'ui', 'src', 'styles', 'tokens.css');
const output = path.join(web, 'projects', 'app', 'public', 'manual');
const ASSETS = ['manual.css', 'manual.js', 'search.js', 'theme.js'];
const FORMATTED = /\.(?:html|css|js|json)$/;

/** Ancho y alto de un PNG (cabecera IHDR). */
function pngSize(buffer) {
  return { width: buffer.readUInt32BE(16), height: buffer.readUInt32BE(20) };
}

function listFiles(dir, prefix = '') {
  let entries;
  try {
    entries = readdirSync(dir, { withFileTypes: true });
  } catch {
    return [];
  }
  return entries.flatMap((entry) =>
    entry.isDirectory()
      ? listFiles(path.join(dir, entry.name), `${prefix}${entry.name}/`)
      : [`${prefix}${entry.name}`],
  );
}

const sameContent = (a, b) =>
  typeof a === 'string' ? a === b.toString('utf8').replace(/\r\n/g, '\n') : a.equals(b);

const manual = buildManual(readFileSync(source, 'utf8'), {
  imageSize: (src) => pngSize(readFileSync(path.join(manualDir, src))),
});

/** Ruta dentro de la carpeta del manual → contenido (texto ya formateado o bytes). */
const files = new Map();
for (const [name, html] of renderSite(manual)) {
  files.set(name, html);
}
files.set('search-index.json', JSON.stringify(manual.searchIndex));
for (const name of ASSETS) {
  files.set(name, readFileSync(path.join(assets, name), 'utf8'));
}
files.set('tokens.css', readFileSync(tokens, 'utf8'));
for (const image of manual.images) {
  files.set(image, readFileSync(path.join(manualDir, image)));
}
for (const [name, content] of files) {
  if (typeof content === 'string' && FORMATTED.test(name)) {
    const filepath = path.join(output, name);
    const options = (await prettier.resolveConfig(filepath)) ?? {};
    files.set(
      name,
      await prettier.format(content.replace(/\r\n/g, '\n'), { ...options, filepath }),
    );
  }
}

const relative = path.relative(process.cwd(), output) || '.';
if (process.argv.includes('--check')) {
  const existing = listFiles(output);
  const missing = [...files.keys()].filter((name) => !existing.includes(name));
  const extra = existing.filter((name) => !files.has(name));
  const changed = [...files].filter(
    ([name, content]) =>
      existing.includes(name) && !sameContent(content, readFileSync(path.join(output, name))),
  );
  const problems = [
    ...missing.map((name) => `falta ${name}`),
    ...extra.map((name) => `sobra ${name}`),
    ...changed.map(([name]) => `cambió ${name}`),
  ];
  if (problems.length > 0) {
    console.error(
      `${relative} no está al día (ejecute \`npm run manual:web\`):\n  ${problems.join('\n  ')}`,
    );
    process.exit(1);
  }
  console.log(`${relative} está al día: ${files.size} archivos.`);
} else {
  rmSync(output, { recursive: true, force: true });
  for (const [name, content] of files) {
    const target = path.join(output, name);
    mkdirSync(path.dirname(target), { recursive: true });
    writeFileSync(target, content);
  }
  const pages = [...files.keys()].filter((name) => name.endsWith('.html')).length;
  console.log(
    `${relative}: ${files.size} archivos (${pages} páginas, ${manual.images.length} imágenes).`,
  );
}
