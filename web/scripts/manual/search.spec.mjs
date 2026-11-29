import { describe, expect, it } from 'vitest';
import { search, snippet } from '../../manual/search.js';

const INDEX = [
  {
    title: 'Configurar la empresa',
    section: 'Configurar la empresa',
    url: 'configurar-la-empresa.html',
    text: 'Antes de facturar, cargue el certificado digital y la resolución.',
  },
  {
    title: 'Certificado digital',
    section: 'Configurar la empresa',
    url: 'configurar-la-empresa.html#certificado-digital',
    text: 'Suba el archivo .p12 del certificado.',
  },
  {
    title: 'Emitir una factura',
    section: 'Emitir documentos',
    url: 'emitir-documentos.html#emitir-una-factura',
    text: 'Elija el cliente y complete las líneas.',
  },
];

describe('search', () => {
  it('finds the entries with every word, ignoring case and accents, title matches first', () => {
    const results = search(INDEX, '  CERTIFICADO dígital ');

    expect(results.map((result) => result.url)).toEqual([
      'configurar-la-empresa.html#certificado-digital',
      'configurar-la-empresa.html',
    ]);
  });

  it('matches words typed without their accents', () => {
    expect(search(INDEX, 'lineas').map((result) => result.title)).toEqual(['Emitir una factura']);
  });

  it('returns nothing for an empty query or a single character', () => {
    expect(search(INDEX, '')).toEqual([]);
    expect(search(INDEX, ' e ')).toEqual([]);
  });

  it('returns nothing when one of the words is missing', () => {
    expect(search(INDEX, 'certificado nómina')).toEqual([]);
  });

  it('caps the number of results', () => {
    expect(search(INDEX, 'el', 2)).toHaveLength(2);
  });
});

describe('snippet', () => {
  it('cuts the text around the first match and marks every word found', () => {
    const text = `${'a'.repeat(100)} cargue el certificado digital y la resolución ${'b'.repeat(100)}`;

    const parts = snippet(text, 'certificado digital', 20);

    expect(parts[0]).toEqual({ text: '…', match: false });
    expect(parts.filter((part) => part.match).map((part) => part.text)).toEqual([
      'certificado',
      'digital',
    ]);
    expect(parts.at(-1)).toEqual({ text: '…', match: false });
  });

  it('marks words typed without accents in the original text', () => {
    const parts = snippet('Complete las líneas.', 'lineas', 80);

    expect(parts).toEqual([
      { text: 'Complete las ', match: false },
      { text: 'líneas', match: true },
      { text: '.', match: false },
    ]);
  });
});
