import { Injectable } from '@angular/core';
import { MatDateFormats, NativeDateAdapter } from '@angular/material/core';

/** Clave de formato para los campos de fecha: siempre DD/MM/AAAA. */
export const AR_DATE_INPUT = 'DD/MM/AAAA';

export const AR_DATE_FORMATS: MatDateFormats = {
  parse: { dateInput: AR_DATE_INPUT },
  display: {
    dateInput: AR_DATE_INPUT,
    monthYearLabel: { year: 'numeric', month: 'short' },
    dateA11yLabel: { year: 'numeric', month: 'long', day: 'numeric' },
    monthYearA11yLabel: { year: 'numeric', month: 'long' }
  }
};

/**
 * Adaptador de fechas de la aplicación. El adaptador nativo de Material interpreta "08/12/2026"
 * como 12 de agosto y acepta años de cualquier largo. Este solo acepta DD/MM/AAAA con año de
 * cuatro cifras (1900–2100) y fechas que existen (rechaza 31/02/2000): lo demás queda inválido y el
 * campo muestra su error.
 */
@Injectable()
export class ArDateAdapter extends NativeDateAdapter {
  override parse(value: unknown, parseFormat?: unknown): Date | null {
    if (typeof value === 'string') {
      const text = value.trim();
      if (!text) return null;
      const match = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(text);
      if (!match) return this.invalid();
      const [day, month, year] = [Number(match[1]), Number(match[2]), Number(match[3])];
      if (year < 1900 || year > 2100) return this.invalid();
      const date = new Date(year, month - 1, day);
      const exists = date.getFullYear() === year && date.getMonth() === month - 1 && date.getDate() === day;
      return exists ? date : this.invalid();
    }
    return super.parse(value, parseFormat);
  }

  override format(date: Date, displayFormat: object): string {
    if ((displayFormat as unknown) === AR_DATE_INPUT) {
      if (!this.isValid(date)) return '';
      const dd = String(date.getDate()).padStart(2, '0');
      const mm = String(date.getMonth() + 1).padStart(2, '0');
      return `${dd}/${mm}/${date.getFullYear()}`;
    }
    return super.format(date, displayFormat);
  }
}

/** Fecha local → "AAAA-MM-DD" (lo que esperan las API). */
export function toIsoDate(date: Date | null | undefined): string | null {
  if (!date || isNaN(date.getTime())) return null;
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

/** "AAAA-MM-DD" → fecha local (sin correrse un día por la zona horaria). */
export function fromIsoDate(value: string | null | undefined): Date | null {
  if (!value) return null;
  const [y, m, d] = value.slice(0, 10).split('-').map(Number);
  return y && m && d ? new Date(y, m - 1, d) : null;
}
