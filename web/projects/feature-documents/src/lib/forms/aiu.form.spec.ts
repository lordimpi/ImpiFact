import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  AIU_ADMINISTRATION,
  AiuModel,
  aiuLines,
  aiuServerErrors,
  applyAiu,
  createAiuForm,
  emptyAiu,
  hasAdministrationLine,
} from './aiu.form';
import { emptyLine } from './invoice.form';

function aiuForm(model: AiuModel) {
  return TestBed.runInInjectionContext(() => createAiuForm(signal(model)));
}

const kinds = (field: { errors: () => readonly { kind: string }[] }) =>
  field.errors().map((error) => error.kind);

describe('AIU form', () => {
  it('adds the contract object as noteAIU to the invoice body', () => {
    const body = applyAiu({ type_document_id: 1, notes: 'Obra' }, { note: '  Remodelación  ' });

    expect(body).toEqual({ type_document_id: 1, notes: 'Obra', noteAIU: 'Remodelación' });
  });

  it('requires the contract object and keeps it within 2000 characters', () => {
    expect(kinds(aiuForm(emptyAiu()).note())).toEqual(['required']);
    expect(kinds(aiuForm({ note: 'x'.repeat(2001) }).note())).toEqual(['maxLength']);
    expect(aiuForm({ note: 'Remodelación de oficinas' })().valid()).toBe(true);
  });

  it('builds the administration, contingencies and profit lines, the first one named as the Api expects', () => {
    const lines = aiuLines();

    expect(lines.map((line) => line.description)).toEqual([
      'Administración',
      'Imprevistos',
      'Utilidad',
    ]);
    expect(lines[0]!.description).toBe(AIU_ADMINISTRATION);
    expect(lines.every((line) => line.unitPrice === null && line.code === '')).toBe(true);
  });

  it('knows whether a line is named exactly «Administración»', () => {
    expect(hasAdministrationLine([{ ...emptyLine(), description: 'Administración' }])).toBe(true);
    expect(hasAdministrationLine([{ ...emptyLine(), description: 'administración' }])).toBe(false);
    expect(hasAdministrationLine([])).toBe(false);
  });

  it('puts the Api error of noteAIU on the contract object and leaves the rest', () => {
    const form = aiuForm({ note: 'x' });

    const { errors, placed } = aiuServerErrors(form, {
      noteAIU: ['El objeto del contrato es obligatorio.'],
      'invoice_lines.0.code': ['Otro error.'],
    });

    expect(errors.map((error) => [error.fieldTree, error.message, error.kind])).toEqual([
      [form.note, 'El objeto del contrato es obligatorio.', 'server'],
    ]);
    expect(placed).toEqual(['noteAIU']);
  });
});
