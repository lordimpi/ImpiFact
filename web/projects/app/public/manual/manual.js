// Comportamiento del manual web: cambio de tema, menú del contenido en pantallas angostas y búsqueda (buscar.html).
// Módulo cargado desde un archivo (la CSP del panel no permite scripts en línea); el contenido se lee igual sin él.
import { search, snippet } from './search.js';

const THEME_KEY = 'impifact.theme';
const root = document.documentElement;

function setupTheme() {
  const button = document.querySelector('.masthead__theme');
  if (!button) {
    return;
  }
  // El nombre dice lo que hace el botón, como en la barra superior del panel.
  const label = () => {
    const dark = root.dataset.theme === 'dark';
    button.setAttribute('aria-label', dark ? 'Activar modo claro' : 'Activar modo oscuro');
    button.classList.toggle('masthead__theme--dark', dark);
  };
  label();
  button.addEventListener('click', () => {
    root.dataset.theme = root.dataset.theme === 'dark' ? 'light' : 'dark';
    try {
      localStorage.setItem(THEME_KEY, root.dataset.theme);
    } catch {
      // Almacenamiento bloqueado: la elección dura hasta cerrar la página.
    }
    label();
  });
}

function setupMenu() {
  const button = document.querySelector('.masthead__menu');
  const sidebar = document.getElementById('indice');
  if (!button || !sidebar) {
    return;
  }
  const toggle = (open) => {
    button.setAttribute('aria-expanded', String(open));
    sidebar.classList.toggle('sidebar--open', open);
  };
  button.addEventListener('click', () => toggle(button.getAttribute('aria-expanded') !== 'true'));
  document.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && sidebar.classList.contains('sidebar--open')) {
      toggle(false);
      button.focus();
    }
  });
  // Un enlace a una parte de la misma página cierra el menú para dejar ver el contenido.
  sidebar.addEventListener('click', (event) => {
    if (event.target instanceof Element && event.target.closest('a')) {
      toggle(false);
    }
  });
}

function renderResults(index, query, status, list) {
  list.replaceChildren();
  const text = query.trim();
  if (text.replace(/\s/g, '').length < 2) {
    status.textContent = 'Escriba al menos dos letras para buscar.';
    return;
  }
  const results = search(index, text);
  if (results.length === 0) {
    status.textContent = `No hay resultados para «${text}». Pruebe con otra palabra.`;
    return;
  }
  status.textContent = `${results.length} ${results.length === 1 ? 'resultado' : 'resultados'} para «${text}».`;
  for (const result of results) {
    const item = document.createElement('li');
    item.className = 'search-result';
    const link = document.createElement('a');
    link.href = result.url;
    link.className = 'search-result__title';
    link.textContent = result.title;
    const section = document.createElement('p');
    section.className = 'search-result__section';
    section.textContent = result.section;
    const excerpt = document.createElement('p');
    excerpt.className = 'search-result__text';
    for (const part of snippet(result.text, text)) {
      if (part.match) {
        const mark = document.createElement('mark');
        mark.textContent = part.text;
        excerpt.append(mark);
      } else {
        excerpt.append(part.text);
      }
    }
    item.append(link, section, excerpt);
    list.append(item);
  }
}

async function setupSearch() {
  const status = document.getElementById('estado-busqueda');
  const list = document.getElementById('resultados-busqueda');
  const form = document.querySelector('.search');
  const input = form?.querySelector('input[name="q"]');
  if (!status || !list || !form || !input) {
    return;
  }
  const query = new URLSearchParams(location.search).get('q') ?? '';
  input.value = query;
  let index;
  try {
    const response = await fetch('search-index.json');
    if (!response.ok) {
      throw new Error(String(response.status));
    }
    index = await response.json();
  } catch {
    status.textContent = 'No se pudo cargar la búsqueda. Use el contenido del manual.';
    return;
  }
  renderResults(index, query, status, list);

  // En esta página la búsqueda se actualiza mientras escribe, y la dirección guarda lo buscado.
  let timer;
  const update = () => {
    const url = new URL(location.href);
    url.searchParams.set('q', input.value);
    history.replaceState(null, '', url);
    renderResults(index, input.value, status, list);
  };
  input.addEventListener('input', () => {
    clearTimeout(timer);
    timer = setTimeout(update, 250);
  });
  form.addEventListener('submit', (event) => {
    event.preventDefault();
    clearTimeout(timer);
    update();
  });
}

setupTheme();
setupMenu();
setupSearch();
