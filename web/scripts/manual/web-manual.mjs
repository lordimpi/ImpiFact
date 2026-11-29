// Manual web: convierte «docs/manual/Manual de uso.md» en páginas HTML estáticas, una por cada título «##», con el
// contenido del manual a la izquierda, anterior y siguiente, anclas en los títulos «###» y el índice de la búsqueda.
// Funciones puras (sin archivos ni red): build-web-manual.mjs lee el Markdown y escribe el resultado. Convierte el mismo
// subconjunto de Markdown que el PDF (e2e/manual/build-pdf.mjs): títulos, párrafos, negrita, cursiva, código, listas
// con un nivel de anidación, imágenes, tablas, notas y enlaces. El Markdown sigue siendo la única fuente del texto.

/** Ids que usan las páginas mismas (y nombres de archivo propios): ningún título los toma. */
const RESERVED_IDS = [
  'index',
  'inicio',
  'buscar',
  'busqueda',
  'contenido',
  'indice',
  'indice-titulo',
  'estado-busqueda',
  'resultados-busqueda',
];

const PDF_HREF = '../ayuda/manual-de-uso.pdf';

/**
 * Escapa el texto para HTML. También `@`, `{` y `}`: el linter revisa los .html con el analizador de plantillas de
 * Angular, que los lee como bloques e interpolaciones.
 */
export function escapeHtml(text) {
  return text
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/@/g, '&#64;')
    .replace(/\{/g, '&#123;')
    .replace(/\}/g, '&#125;');
}

export function slug(text) {
  return text
    .toLowerCase()
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-|-$/g, '');
}

/** Negrita, cursiva, código y enlaces de una línea; `link` decide a dónde apunta cada enlace. */
function inline(text, link = (href) => href) {
  const codes = [];
  let html = escapeHtml(text).replace(/`([^`]+)`/g, (_, code) => {
    codes.push(`<code>${code}</code>`);
    return `\u0000${codes.length - 1}\u0000`;
  });
  html = html
    .replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>')
    .replace(/(^|[^*])\*([^*\s][^*]*)\*/g, '$1<em>$2</em>')
    .replace(
      /\[([^\]]+)\]\(([^)]+)\)/g,
      (_, label, href) => `<a href="${link(href)}">${label}</a>`,
    );
  return html.replace(/\u0000(\d+)\u0000/g, (_, index) => codes[Number(index)]);
}

/** El mismo texto sin las marcas de Markdown, para la búsqueda. */
function plain(text) {
  return text
    .replace(/`([^`]+)`/g, '$1')
    .replace(/\*\*([^*]+)\*\*/g, '$1')
    .replace(/(^|[^*])\*([^*\s][^*]*)\*/g, '$1$2')
    .replace(/\[([^\]]+)\]\(([^)]+)\)/g, '$1');
}

const CALLOUTS = {
  advertencia: 'danger',
  importante: 'warning',
  nota: 'info',
  consejo: 'info',
};

/** Bloques del Markdown, en orden: títulos, imágenes, notas, tablas, listas y párrafos. */
function parseBlocks(markdown) {
  const lines = markdown
    .replace(/<!--[\s\S]*?-->/g, '')
    .replace(/\r\n/g, '\n')
    .split('\n');
  const blocks = [];
  let index = 0;
  const isBlockStart = (line) =>
    /^(#{1,6} |> |\| |!\[|\s*[-*] |\s*\d+\. )/.test(line) || line.trim() === '';
  const listItem = /^(\s*)([-*]|\d+\.) (.*)$/;

  while (index < lines.length) {
    const line = lines[index];

    if (line.trim() === '') {
      index++;
      continue;
    }

    const heading = /^(#{1,6}) (.*)$/.exec(line);
    if (heading) {
      blocks.push({ type: 'heading', level: heading[1].length, text: heading[2].trim() });
      index++;
      continue;
    }

    const picture = /^!\[([^\]]*)\]\(([^)]+)\)\s*$/.exec(line);
    if (picture) {
      blocks.push({ type: 'image', alt: picture[1], src: picture[2] });
      index++;
      continue;
    }

    if (line.startsWith('> ')) {
      const quote = [];
      while (index < lines.length && lines[index].startsWith('>')) {
        quote.push(lines[index].replace(/^>\s?/, ''));
        index++;
      }
      const text = quote.join(' ');
      const label = /^\*\*([^*:]+)/.exec(text)?.[1]?.toLowerCase() ?? '';
      const kind = Object.entries(CALLOUTS).find(([key]) => label.startsWith(key))?.[1] ?? 'info';
      blocks.push({ type: 'callout', kind, text });
      continue;
    }

    if (line.startsWith('|')) {
      const rows = [];
      while (index < lines.length && lines[index].startsWith('|')) {
        rows.push(
          lines[index]
            .replace(/^\||\|$/g, '')
            .split('|')
            .map((cell) => cell.trim()),
        );
        index++;
      }
      const [head, , ...body] = rows;
      blocks.push({ type: 'table', head, rows: body });
      continue;
    }

    if (listItem.test(line)) {
      // Un nivel de anidación: sublista con sangría de 2 o más espacios.
      const items = [];
      const ordered = /\d+\./.test(listItem.exec(line)[2]);
      while (index < lines.length && listItem.test(lines[index])) {
        const [, indent, marker, text] = listItem.exec(lines[index]);
        if (indent.length >= 2 && items.length > 0) {
          const parent = items.at(-1);
          parent.children.ordered = /\d+\./.test(marker);
          parent.children.items.push(text);
        } else {
          items.push({ text, children: { ordered: false, items: [] } });
        }
        index++;
      }
      blocks.push({ type: 'list', ordered, items });
      continue;
    }

    const paragraph = [];
    while (index < lines.length && !isBlockStart(lines[index])) {
      paragraph.push(lines[index].trim());
      index++;
    }
    if (paragraph.length === 0) {
      paragraph.push(line.trim());
      index++;
    }
    blocks.push({ type: 'paragraph', text: paragraph.join(' ') });
  }
  return blocks;
}

function blockText(block) {
  switch (block.type) {
    case 'image':
      return block.alt;
    case 'table':
      return [block.head, ...block.rows].flat().map(plain).join(' ');
    case 'list':
      return block.items
        .flatMap((item) => [item.text, ...item.children.items])
        .map(plain)
        .join(' ');
    default:
      return plain(block.text);
  }
}

const IMAGE_SRC = /^img\/[A-Za-z0-9._-]+\.(?:png|jpe?g|webp|svg)$/;

/**
 * Arma el manual web desde el Markdown: el título «#», una página por «##» (con sus bloques ya en HTML y sus títulos
 * «###» y «####» con id único), las imágenes que hay que copiar y el índice de la búsqueda (una entrada por página y
 * por cada parte, en texto plano). `imageSize(src)` da el ancho y el alto de cada imagen, para reservar su espacio.
 */
export function buildManual(markdown, { imageSize } = {}) {
  const blocks = parseBlocks(markdown);
  const taken = new Set(RESERVED_IDS);
  const unique = (text) => {
    const base = slug(text) || 'seccion';
    let id = base;
    for (let n = 2; taken.has(id); n++) {
      id = `${base}-${n}`;
    }
    taken.add(id);
    return id;
  };

  let title = '';
  const sections = [];
  const anchors = new Map();
  for (const block of blocks) {
    if (block.type === 'heading' && block.level === 1) {
      title = block.text;
      continue;
    }
    if (block.type === 'heading' && block.level === 2) {
      const id = unique(block.text);
      const file = `${id}.html`;
      anchors.set(id, { file, page: true });
      sections.push({
        number: sections.length + 1,
        title: block.text,
        id,
        file,
        blocks: [],
        headings: [],
      });
      continue;
    }
    const current = sections.at(-1);
    if (!current) {
      // Antes del primer «##» solo va el título del manual; lo demás no tiene página.
      continue;
    }
    if (block.type === 'heading') {
      block.id = unique(block.text);
      anchors.set(block.id, { file: current.file, page: false });
      current.headings.push({ level: block.level, id: block.id, text: block.text });
    }
    current.blocks.push(block);
  }

  const images = [];
  let figure = 0;
  for (const section of sections) {
    const link = (href) => {
      if (!href.startsWith('#')) {
        return href;
      }
      const target = anchors.get(href.slice(1));
      if (!target) {
        throw new Error(
          `El enlace ${href} de «${section.title}» no apunta a ningún título del manual.`,
        );
      }
      if (target.file === section.file) {
        return href;
      }
      return target.page ? target.file : `${target.file}${href}`;
    };
    const html = [];
    const tableNames = new Map();
    let context = section.title;
    for (const block of section.blocks) {
      switch (block.type) {
        case 'heading': {
          const level = Math.min(block.level - 1, 6);
          context = block.text;
          html.push(`<h${level} id="${block.id}">${inline(block.text, link)}</h${level}>`);
          break;
        }
        case 'image': {
          const src = block.src.replace(/^\.\//, '');
          if (!IMAGE_SRC.test(src)) {
            throw new Error(`Las imágenes del manual van en img/ (docs/manual/img): ${block.src}`);
          }
          if (!images.includes(src)) {
            images.push(src);
          }
          figure++;
          const size = imageSize?.(src);
          const dimensions = size ? ` width="${size.width}" height="${size.height}"` : '';
          const portrait = size && size.height > size.width;
          html.push(
            `<figure class="${portrait ? 'figure figure--phone' : 'figure'}">` +
              `<a href="${src}"><img src="${src}" alt="${escapeHtml(block.alt)}"${dimensions} loading="lazy" /></a>` +
              `<figcaption><span>Figura ${figure}.</span> ${inline(block.alt, link)}</figcaption></figure>`,
          );
          break;
        }
        case 'callout':
          html.push(
            `<div class="callout callout--${block.kind}" role="note"><p>${inline(block.text, link)}</p></div>`,
          );
          break;
        case 'table': {
          const count = (tableNames.get(context) ?? 0) + 1;
          tableNames.set(context, count);
          const name = `Tabla: ${context}${count > 1 ? ` (${count})` : ''}`;
          const head = block.head
            .map((cell) => `<th scope="col">${inline(cell, link)}</th>`)
            .join('');
          const rows = block.rows
            .map(
              (row) => `<tr>${row.map((cell) => `<td>${inline(cell, link)}</td>`).join('')}</tr>`,
            )
            .join('');
          html.push(
            `<div class="table-wrap" role="region" aria-label="${escapeHtml(name)}" tabindex="0">` +
              `<table><thead><tr>${head}</tr></thead><tbody>${rows}</tbody></table></div>`,
          );
          break;
        }
        case 'list': {
          const tag = block.ordered ? 'ol' : 'ul';
          const items = block.items
            .map((item) => {
              const childTag = item.children.ordered ? 'ol' : 'ul';
              const children = item.children.items.length
                ? `<${childTag}>${item.children.items
                    .map((child) => `<li>${inline(child, link)}</li>`)
                    .join('')}</${childTag}>`
                : '';
              return `<li>${inline(item.text, link)}${children}</li>`;
            })
            .join('');
          html.push(`<${tag}>${items}</${tag}>`);
          break;
        }
        default:
          html.push(`<p>${inline(block.text, link)}</p>`);
      }
    }
    section.html = html.join('\n');
  }

  const searchIndex = [];
  for (const section of sections) {
    let entry = { title: section.title, section: section.title, url: section.file, parts: [] };
    searchIndex.push(entry);
    for (const block of section.blocks) {
      if (block.type === 'heading') {
        entry = {
          title: block.text,
          section: section.title,
          url: `${section.file}#${block.id}`,
          parts: [],
        };
        searchIndex.push(entry);
      } else {
        entry.parts.push(blockText(block));
      }
    }
  }

  return {
    title,
    images,
    sections: sections.map(({ number, title, id, file, headings, html }) => ({
      number,
      title,
      id,
      file,
      headings,
      html,
    })),
    searchIndex: searchIndex.map(({ title, section, url, parts }) => ({
      title,
      section,
      url,
      text: parts.join(' ').replace(/\s+/g, ' ').trim(),
    })),
  };
}

// ---------------------------------------------------------------------------------------------------------------
// Páginas.
// ---------------------------------------------------------------------------------------------------------------

const MOON =
  '<svg class="icon-moon" viewBox="0 0 24 24" aria-hidden="true" focusable="false"><path d="M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z" /></svg>';
const SUN =
  '<svg class="icon-sun" viewBox="0 0 24 24" aria-hidden="true" focusable="false"><circle cx="12" cy="12" r="4" />' +
  '<path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4" /></svg>';
const MENU =
  '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><path d="M4 6h16M4 12h16M4 18h16" /></svg>';

function sidebar(manual, current) {
  const items = manual.sections
    .map((section) => {
      const isCurrent = section.file === current;
      const children = isCurrent
        ? section.headings
            .filter((heading) => heading.level === 3)
            .map((heading) => `<li><a href="#${heading.id}">${inline(heading.text)}</a></li>`)
            .join('')
        : '';
      return (
        `<li><a href="${section.file}"${isCurrent ? ' aria-current="page"' : ''}>${inline(section.title)}</a>` +
        `${children ? `<ol>${children}</ol>` : ''}</li>`
      );
    })
    .join('\n');
  const home = `<li><a href="index.html"${current === 'index.html' ? ' aria-current="page"' : ''}>Inicio</a></li>`;
  return `<nav id="indice" class="sidebar" aria-labelledby="indice-titulo">
<p id="indice-titulo" class="sidebar__title">Contenido</p>
<ol>
${home}
${items}
</ol>
<p class="sidebar__pdf"><a href="${PDF_HREF}">Descargar el manual en PDF</a></p>
</nav>`;
}

function pager(previous, next) {
  const link = (target, rel, label) =>
    `<a class="pager__link pager__link--${rel}" href="${target.file}" rel="${rel}"><span>${label}</span> ${inline(target.title)}</a>`;
  const links = [
    previous ? link(previous, 'prev', 'Anterior') : '',
    next ? link(next, 'next', 'Siguiente') : '',
  ].filter(Boolean);
  return links.length
    ? `<nav class="pager" aria-label="Anterior y siguiente">\n${links.join('\n')}\n</nav>`
    : '';
}

function htmlPage({ manual, file, title, article, navigation = '' }) {
  return `<!doctype html>
<html lang="es-CO" data-theme="light">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>${escapeHtml(title)}</title>
<link rel="icon" type="image/x-icon" href="../favicon.ico" />
<link rel="stylesheet" href="tokens.css" />
<link rel="stylesheet" href="manual.css" />
<script src="theme.js"></script>
<script type="module" src="manual.js"></script>
</head>
<body>
<a class="skip-link" href="#contenido">Saltar al contenido</a>
<header class="masthead">
<button type="button" class="masthead__button masthead__menu" aria-expanded="false" aria-controls="indice">${MENU}Contenido</button>
<a class="masthead__brand" href="index.html">ImpiFact <span>Manual de uso</span></a>
<form class="search" role="search" action="buscar.html" method="get" aria-label="Buscar en el manual">
<label class="ui-visually-hidden" for="buscar">Buscar en el manual</label>
<input id="buscar" type="search" name="q" placeholder="Buscar en el manual" autocomplete="off" />
<button type="submit">Buscar</button>
</form>
<button type="button" class="masthead__button masthead__theme" aria-label="Activar modo oscuro">${MOON}${SUN}</button>
</header>
<div class="layout">
${sidebar(manual, file)}
<main id="contenido" tabindex="-1">
<article class="content">
${article}
</article>
${navigation}
</main>
</div>
<footer class="footer">
<p>Las pantallas de este manual muestran datos de ejemplo ficticios. <a href="../">Ir al panel</a></p>
</footer>
</body>
</html>
`;
}

/**
 * Las páginas del manual web, en orden: inicio (index.html), búsqueda (buscar.html) y una por sección. Cada una carga
 * solo archivos (tokens.css, manual.css, theme.js, manual.js): la CSP del panel no deja scripts ni estilos en línea.
 */
export function renderSite(manual) {
  const pages = new Map();
  const home = { file: 'index.html', title: 'Inicio' };
  const fullTitle = (title) => `${title} · ${manual.title}`;

  const chapters = manual.sections
    .map((section) => {
      const parts = section.headings
        .filter((heading) => heading.level === 3)
        .map(
          (heading) =>
            `<li><a href="${section.file}#${heading.id}">${inline(heading.text)}</a></li>`,
        )
        .join('');
      return `<li><h2><a href="${section.file}">${inline(section.title)}</a></h2>${parts ? `<ul>${parts}</ul>` : ''}</li>`;
    })
    .join('\n');
  pages.set(
    'index.html',
    htmlPage({
      manual,
      file: 'index.html',
      title: manual.title,
      article: `<h1 id="inicio">${inline(manual.title)}</h1>
<p class="lead">Guía paso a paso del panel de ImpiFact. Elija un capítulo o busque una palabra.</p>
<ol class="chapters">
${chapters}
</ol>`,
      navigation: pager(null, manual.sections[0]),
    }),
  );

  pages.set(
    'buscar.html',
    htmlPage({
      manual,
      file: 'buscar.html',
      title: fullTitle('Buscar'),
      article: `<h1 id="busqueda">Buscar en el manual</h1>
<p id="estado-busqueda" class="search-status" role="status"></p>
<noscript><p>La búsqueda necesita JavaScript. Use el contenido del manual.</p></noscript>
<ol id="resultados-busqueda" class="search-results"></ol>`,
    }),
  );

  manual.sections.forEach((section, index) => {
    pages.set(
      section.file,
      htmlPage({
        manual,
        file: section.file,
        title: fullTitle(section.title),
        article: `<p class="eyebrow">Capítulo ${section.number} de ${manual.sections.length}</p>
<h1 id="${section.id}">${inline(section.title)}</h1>
${section.html}`,
        navigation: pager(
          index === 0 ? home : manual.sections[index - 1],
          manual.sections[index + 1],
        ),
      }),
    );
  });
  return pages;
}
