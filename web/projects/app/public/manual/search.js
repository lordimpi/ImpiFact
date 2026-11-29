// Búsqueda del manual web en el navegador, sobre search-index.json (una entrada por página y por cada parte «###»,
// generado por `npm run manual:web`). Sin dependencias: compara palabras sin mayúsculas ni tildes.

/** Texto sin mayúsculas ni tildes ni diéresis: «Línea» y «linea» son iguales. */
export function fold(text) {
  return text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
}

function terms(query) {
  return fold(query)
    .split(/\s+/)
    .filter((term) => term.length > 0);
}

/**
 * Entradas que tienen todas las palabras de la búsqueda (en el título o en el texto), primero las que las tienen en el
 * título y después las que más veces las repiten; a igual puntaje, en el orden del manual. Una búsqueda de menos de dos
 * letras no devuelve nada.
 */
export function search(index, query, limit = 50) {
  const words = terms(query);
  if (words.join('').length < 2) {
    return [];
  }
  const scored = [];
  index.forEach((entry, position) => {
    const title = fold(entry.title);
    const text = fold(entry.text);
    let score = 0;
    for (const word of words) {
      const inTitle = title.includes(word);
      const inText = text.split(word).length - 1;
      if (!inTitle && inText === 0) {
        return;
      }
      score += (inTitle ? 100 : 0) + inText;
    }
    scored.push({ entry, score, position });
  });
  return scored
    .sort((a, b) => b.score - a.score || a.position - b.position)
    .slice(0, limit)
    .map(({ entry }) => entry);
}

/**
 * Fragmento del texto alrededor de la primera palabra encontrada, en partes: `match` marca cada palabra de la búsqueda
 * (para resaltarla con <mark>). Si el texto se corta, el fragmento empieza o termina en «…».
 */
export function snippet(text, query, radius = 90) {
  const words = terms(query);
  // Cada carácter del texto con su forma sin tildes, para ubicar las palabras en el texto original.
  const chars = [...text];
  const folded = chars.map((char) => fold(char));
  const flat = folded.join('');
  const starts = [];
  let offset = 0;
  for (const piece of folded) {
    starts.push(offset);
    offset += piece.length;
  }
  const charAt = (flatIndex) => {
    let index = starts.findIndex((start) => start > flatIndex);
    index = index === -1 ? chars.length : index;
    return index - 1;
  };

  const ranges = [];
  for (const word of words) {
    let from = flat.indexOf(word);
    while (from !== -1) {
      ranges.push([charAt(from), charAt(from + word.length - 1) + 1]);
      from = flat.indexOf(word, from + word.length);
    }
  }
  ranges.sort((a, b) => a[0] - b[0]);

  const first = ranges[0]?.[0] ?? 0;
  const start = Math.max(0, first - radius);
  const end = Math.min(chars.length, first + radius * 2);
  const parts = [];
  if (start > 0) {
    parts.push({ text: '…', match: false });
  }
  let cursor = start;
  for (const [from, to] of ranges) {
    if (from < cursor || to > end) {
      continue;
    }
    if (from > cursor) {
      parts.push({ text: chars.slice(cursor, from).join(''), match: false });
    }
    parts.push({ text: chars.slice(from, to).join(''), match: true });
    cursor = to;
  }
  if (cursor < end) {
    parts.push({ text: chars.slice(cursor, end).join(''), match: false });
  }
  if (end < chars.length) {
    parts.push({ text: '…', match: false });
  }
  return parts;
}
