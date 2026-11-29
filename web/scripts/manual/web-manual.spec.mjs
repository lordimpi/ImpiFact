import { describe, expect, it } from 'vitest';
import { buildManual, renderSite } from './web-manual.mjs';

const MARKDOWN = `<!--
Nota para quien mantiene el documento.
-->

# Manual de prueba

## Primera parte

Texto con **negrita** y un [enlace a la segunda](#detalles-de-la-segunda) y [otro interno](#un-detalle).

### Un detalle

![Captura de ejemplo.](img/a.png)

| Rol | Qué |
| --- | --- |
| Dueño | Todo |

### Repetido

Uno.

## Segunda parte

> **Nota:** cuidado.

### Detalles de la segunda

- uno
- dos

#### Más hondo

Texto final con el correo ana@example.test y {llaves}.

### Repetido

Dos.
`;

const imageSize = () => ({ width: 1366, height: 768 });
const manual = () => buildManual(MARKDOWN, { imageSize });
const section = (file) => manual().sections.find((candidate) => candidate.file === file);

describe('buildManual', () => {
  it('splits the manual into one page per level-two heading, in order', () => {
    const { title, sections } = manual();

    expect(title).toBe('Manual de prueba');
    expect(sections.map(({ number, title, file }) => ({ number, title, file }))).toEqual([
      { number: 1, title: 'Primera parte', file: 'primera-parte.html' },
      { number: 2, title: 'Segunda parte', file: 'segunda-parte.html' },
    ]);
    expect(section('primera-parte.html').html).not.toContain('Detalles de la segunda');
    expect(section('segunda-parte.html').html).toContain('cuidado');
  });

  it('drops the maintainer comments', () => {
    const html = manual()
      .sections.map((page) => page.html)
      .join('');

    expect(html).not.toContain('Nota para quien mantiene');
  });

  it('renders the subsections one level up with anchors and lists them for the page', () => {
    const second = section('segunda-parte.html');

    expect(second.headings).toEqual([
      { level: 3, id: 'detalles-de-la-segunda', text: 'Detalles de la segunda' },
      { level: 4, id: 'mas-hondo', text: 'Más hondo' },
      { level: 3, id: 'repetido-2', text: 'Repetido' },
    ]);
    expect(second.html).toContain('<h2 id="detalles-de-la-segunda">Detalles de la segunda</h2>');
    expect(second.html).toContain('<h3 id="mas-hondo">Más hondo</h3>');
  });

  it('keeps every anchor unique across the manual', () => {
    expect(section('primera-parte.html').html).toContain('<h2 id="repetido">');
    expect(section('segunda-parte.html').html).toContain('<h2 id="repetido-2">');
  });

  it('points links to an anchor on another page at that page', () => {
    const html = section('primera-parte.html').html;

    expect(html).toContain(
      '<a href="segunda-parte.html#detalles-de-la-segunda">enlace a la segunda</a>',
    );
    expect(html).toContain('<a href="#un-detalle">otro interno</a>');
  });

  it('points a link to a level-two heading at its page', () => {
    const { sections } = buildManual('# M\n\n## Uno\n\nVea [la otra](#dos).\n\n## Dos\n\nFin.\n');

    expect(sections[0].html).toContain('<a href="dos.html">la otra</a>');
  });

  it('keeps the image paths relative to the manual, with their size, and lists the images to copy', () => {
    const { images } = manual();
    const html = section('primera-parte.html').html;

    expect(images).toEqual(['img/a.png']);
    expect(html).toContain('src="img/a.png"');
    expect(html).toContain('width="1366" height="768"');
    expect(html).toContain('alt="Captura de ejemplo."');
    expect(html).toContain('<figcaption><span>Figura 1.</span> Captura de ejemplo.</figcaption>');
  });

  it('refuses an image outside the img folder of the manual', () => {
    expect(() =>
      buildManual('# M\n\n## Uno\n\n![Fuera.](../secreto.png)\n', { imageSize }),
    ).toThrow(/img\//);
  });

  it('wraps each table in a focusable region named after its subsection', () => {
    const html = section('primera-parte.html').html;

    expect(html).toContain(
      '<div class="table-wrap" role="region" aria-label="Tabla: Un detalle" tabindex="0"><table>',
    );
    expect(html).toContain('<th scope="col">Rol</th>');
    expect(html).toContain('<td>Dueño</td>');
  });

  it('renders the notes as labelled callouts', () => {
    expect(section('segunda-parte.html').html).toContain(
      '<div class="callout callout--info" role="note"><p><strong>Nota:</strong> cuidado.</p></div>',
    );
  });

  it('escapes the characters the Angular template parser of the linter reads as syntax', () => {
    const html = section('segunda-parte.html').html;

    expect(html).toContain('ana&#64;example.test');
    expect(html).toContain('&#123;llaves&#125;');
  });

  it('indexes the introduction and every subsection of each page as plain text', () => {
    const { searchIndex } = manual();

    expect(searchIndex).toContainEqual({
      title: 'Primera parte',
      section: 'Primera parte',
      url: 'primera-parte.html',
      text: 'Texto con negrita y un enlace a la segunda y otro interno.',
    });
    expect(searchIndex).toContainEqual({
      title: 'Un detalle',
      section: 'Primera parte',
      url: 'primera-parte.html#un-detalle',
      text: 'Captura de ejemplo. Rol Qué Dueño Todo',
    });
    expect(searchIndex).toContainEqual({
      title: 'Más hondo',
      section: 'Segunda parte',
      url: 'segunda-parte.html#mas-hondo',
      text: 'Texto final con el correo ana@example.test y {llaves}.',
    });
    expect(searchIndex.map((entry) => entry.url)).toEqual([
      'primera-parte.html',
      'primera-parte.html#un-detalle',
      'primera-parte.html#repetido',
      'segunda-parte.html',
      'segunda-parte.html#detalles-de-la-segunda',
      'segunda-parte.html#mas-hondo',
      'segunda-parte.html#repetido-2',
    ]);
  });
});

describe('renderSite', () => {
  const site = () => renderSite(manual());

  it('writes a start page, a search page and one page per section', () => {
    expect([...site().keys()]).toEqual([
      'index.html',
      'buscar.html',
      'primera-parte.html',
      'segunda-parte.html',
    ]);
  });

  it('gives each page its title, landmarks, skip link and the files it needs, without inline code', () => {
    const page = site().get('primera-parte.html');

    expect(page).toMatch(/^<!doctype html>\n<html lang="es-CO" data-theme="light">/);
    expect(page).toContain('<title>Primera parte · Manual de prueba</title>');
    expect(page).toContain('<a class="skip-link" href="#contenido">Saltar al contenido</a>');
    expect(page).toContain('<main id="contenido" tabindex="-1">');
    expect(page).toContain('<h1 id="primera-parte">Primera parte</h1>');
    expect(page).toContain('<link rel="stylesheet" href="tokens.css" />');
    expect(page).toContain('<link rel="stylesheet" href="manual.css" />');
    expect(page).toContain('<script src="theme.js"></script>');
    expect(page).toContain('<script type="module" src="manual.js"></script>');
    expect(page).not.toMatch(/<script(?![^>]*\bsrc=)[^>]*>/);
    expect(page).not.toMatch(/\sstyle=|<style/);
  });

  it('marks the current page in the table of contents and lists its subsections', () => {
    const page = site().get('primera-parte.html');

    expect(page).toContain('<a href="primera-parte.html" aria-current="page">');
    expect(page).toContain('<a href="#un-detalle">Un detalle</a>');
    expect(page).not.toContain('<a href="segunda-parte.html#detalles-de-la-segunda">Detalles');
  });

  it('links each page to the previous and the next one', () => {
    const first = site().get('primera-parte.html');
    const last = site().get('segunda-parte.html');

    expect(first).toMatch(/<a class="pager__link pager__link--prev" href="index.html" rel="prev">/);
    expect(first).toMatch(
      /<a class="pager__link pager__link--next" href="segunda-parte.html" rel="next">/,
    );
    expect(last).toMatch(/href="primera-parte.html" rel="prev"/);
    expect(last).not.toContain('rel="next"');
  });

  it('lists every section and its level-three subsections on the start page', () => {
    const start = site().get('index.html');

    expect(start).toContain('<h1 id="inicio">Manual de prueba</h1>');
    expect(start).toContain('<h2><a href="segunda-parte.html">Segunda parte</a></h2>');
    expect(start).toContain(
      '<a href="segunda-parte.html#detalles-de-la-segunda">Detalles de la segunda</a>',
    );
    expect(start).not.toContain('segunda-parte.html#mas-hondo');
  });

  it('gives the search page a status region for the results', () => {
    const search = site().get('buscar.html');

    expect(search).toContain('<p id="estado-busqueda" class="search-status" role="status">');
    expect(search).toContain('<ol id="resultados-busqueda" class="search-results"></ol>');
  });
});
