import * as ExcelJS from 'exceljs';
import { normalizeHeader } from './excel';

/**
 * Importación de notas tolerante a formatos. El docente sube el archivo tal como lo tiene y acá se
 * resuelve todo, sin pedirle que lo convierta:
 * - Excel .xlsx (cualquier hoja: se elige la que tenga la planilla).
 * - ".xls" que en realidad es una página HTML (así exporta la planilla de calificaciones del sistema
 *   provincial: «PLANILLA DE CALIFICACIONES» con Nro Doc., IEv1…IEv10, Rec1…Rec5, IEFI).
 * - CSV o texto separado por «;», «,» o tabulaciones.
 * Encuentra la fila de encabezados aunque haya títulos arriba, reconoce al alumno por legajo, DNI o
 * nombre, y relaciona las columnas con las instancias de la planilla por nombre o por orden
 * (IEv1 → primera instancia, Rec1 → primer recuperatorio, IEFI → IEFI).
 */

export interface ImportEvaluation { id: number; name: string; isRecovery: boolean; }
export interface ImportStudent { legajoNumber: string | null; dni: string | null; studentName: string; }

export interface GradeImportResult<S> {
  /** Notas a cargar: alumno, instancia y el texto tal como lo entiende la planilla («A» = ausente). */
  grades: { student: S; evaluationId: number; text: string }[];
  /** Columna del archivo → instancia de la planilla (para mostrarle al docente qué se cargó dónde). */
  mapping: { column: string; evaluation: string }[];
  /** Filas del archivo cuyo alumno no está en la planilla (número de fila y cómo figura). */
  unknownRows: { rowNumber: number; label: string }[];
  /** Columnas con notas que no tienen instancia en la planilla (no se cargan). */
  unmatchedColumns: string[];
}

export class GradeImportError extends Error {}

// ── Lectura del archivo ────────────────────────────────────────────────

/** Una hoja leída como grilla de textos (fila 1 = índice 0). */
export type Grid = string[][];

/** Lee el archivo según su contenido real (no según la extensión) y devuelve sus hojas. */
export async function readSpreadsheet(file: Blob): Promise<Grid[]> {
  const buffer = await readAsArrayBuffer(file);
  const bytes = new Uint8Array(buffer.slice(0, 8));
  // .xlsx (y .ods) son archivos ZIP: empiezan con «PK».
  if (bytes[0] === 0x50 && bytes[1] === 0x4b) return readXlsx(buffer);
  // Excel 97-2003 binario real (OLE): no se puede leer en el navegador sin otra librería.
  if (bytes[0] === 0xd0 && bytes[1] === 0xcf && bytes[2] === 0x11 && bytes[3] === 0xe0) {
    throw new GradeImportError('Este archivo es un Excel 97-2003 (.xls binario). Ábralo en Excel y use «Guardar como» → Libro de Excel (.xlsx).');
  }
  const text = decodeText(buffer);
  if (/<table[\s>]/i.test(text)) return readHtmlTables(text);
  return [readDelimited(text)];
}

async function readXlsx(buffer: ArrayBuffer): Promise<Grid[]> {
  const workbook = new ExcelJS.Workbook();
  try {
    await workbook.xlsx.load(buffer);
  } catch {
    throw new GradeImportError('No se pudo abrir el archivo. Si es de LibreOffice (.ods), guárdelo como .xlsx.');
  }
  return workbook.worksheets.map(sheet => {
    const grid: Grid = [];
    sheet.eachRow({ includeEmpty: true }, (row, rowNumber) => {
      grid[rowNumber - 1] = (row.values as unknown[]).slice(1).map(cellText);
    });
    for (let i = 0; i < grid.length; i++) grid[i] ??= [];
    return grid;
  });
}

function decodeText(buffer: ArrayBuffer): string {
  const utf8 = new TextDecoder('utf-8').decode(buffer);
  // Si no es UTF-8 válido (aparece el carácter de reemplazo) se prueba con Windows-1252 (Excel en español).
  if (!utf8.includes('�')) return utf8.replace(/^﻿/, '');
  try { return new TextDecoder('windows-1252').decode(buffer); } catch { return utf8; }
}

/** Tablas HTML a grillas, respetando colspan y rowspan para que las columnas queden alineadas. */
export function readHtmlTables(html: string): Grid[] {
  const doc = new DOMParser().parseFromString(html, 'text/html');
  return Array.from(doc.querySelectorAll('table')).map(table => {
    const grid: Grid = [];
    Array.from(table.querySelectorAll('tr')).forEach((tr, r) => {
      grid[r] ??= [];
      let c = 0;
      for (const cell of Array.from(tr.children).filter(el => /^(TD|TH)$/.test(el.tagName))) {
        while (grid[r][c] !== undefined) c++;
        const text = cleanCellText(cell.textContent ?? '');
        const colspan = Math.max(1, Number(cell.getAttribute('colspan')) || 1);
        const rowspan = Math.max(1, Number(cell.getAttribute('rowspan')) || 1);
        for (let dr = 0; dr < rowspan; dr++) {
          grid[r + dr] ??= [];
          for (let dc = 0; dc < colspan; dc++) grid[r + dr][c + dc] = dc === 0 && dr === 0 ? text : '';
        }
        c += colspan;
      }
    });
    return grid.map(row => Array.from(row, v => v ?? ''));
  });
}

/** CSV / texto: detecta el separador (;  ,  tabulación) y respeta las comillas. */
export function readDelimited(text: string): Grid {
  const lines = text.replace(/^﻿/, '').split(/\r?\n/);
  const sample = lines.slice(0, 20).join('\n');
  const separator = [';', '\t', ','].map(s => ({ s, n: sample.split(s).length })).sort((a, b) => b.n - a.n)[0].s;
  return lines.map(line => {
    const out: string[] = [];
    let current = '';
    let quoted = false;
    for (let i = 0; i < line.length; i++) {
      const ch = line[i];
      if (ch === '"') {
        if (quoted && line[i + 1] === '"') { current += '"'; i++; } else quoted = !quoted;
      } else if (ch === separator && !quoted) { out.push(current); current = ''; } else current += ch;
    }
    out.push(current);
    return out.map(cleanCellText);
  });
}

// ── Interpretación ─────────────────────────────────────────────────────

type ColumnRole =
  | { kind: 'legajo' } | { kind: 'dni' } | { kind: 'fullName' } | { kind: 'lastName' } | { kind: 'firstName' }
  | { kind: 'evaluation'; group: 'regular' | 'recovery' | 'final'; index: number | null };

const ORDINALS: Record<string, number> = {
  primer: 1, primero: 1, primera: 1, segundo: 2, segunda: 2, tercer: 3, tercero: 3, tercera: 3,
  cuarto: 4, cuarta: 4, quinto: 5, quinta: 5, sexto: 6, sexta: 6
};

/** Número de la instancia dentro del encabezado: «IEv2», «2do Parcial», «Parcial 2», «Segundo parcial». */
function ordinalOf(header: string): number | null {
  const lower = header.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  const digits = lower.match(/(\d+)/);
  if (digits) return Number(digits[1]);
  for (const [word, n] of Object.entries(ORDINALS)) if (new RegExp(`\\b${word}\\b`).test(lower)) return n;
  return null;
}

function roleOf(header: string): ColumnRole | null {
  const h = normalizeHeader(header);
  if (!h) return null;
  if (/^(n|nro|num|numero)?legajo$/.test(h)) return { kind: 'legajo' };
  if (/^(dni|nrodni|ndni|documento|nrodoc|ndoc|nrodocumento|numerodedocumento|nrodedocumento|doc)$/.test(h)) return { kind: 'dni' };
  if (/^(alumno|alumna|estudiante|apellidoynombres?|apellidosynombres?|nombreyapellido|nombresyapellidos?|nombrecompleto)$/.test(h)) return { kind: 'fullName' };
  if (/^apellidos?$/.test(h)) return { kind: 'lastName' };
  if (/^nombres?$/.test(h)) return { kind: 'firstName' };
  if (/iefi|integrador/.test(h)) return { kind: 'evaluation', group: 'final', index: null };
  // Resultados calculados (no son instancias que se carguen): se ignoran.
  if (/(final|promedio|condicion|estado|examen|situacion|observ|sexo|asistencia)/.test(h)) return null;
  if (/^(rec|recup|recuperatorio|recuperacion)/.test(h) || /(recuperatorio|recuperacion)/.test(h)) {
    return { kind: 'evaluation', group: 'recovery', index: ordinalOf(header) };
  }
  if (/^iev\d+$/.test(h) || /(parcial|instancia|evaluacion|nota|tp|trabajopractico)/.test(h)) {
    return { kind: 'evaluation', group: 'regular', index: ordinalOf(header) };
  }
  return null;
}

/** «AUS», «Ausente», «A» → A; «-», «—», «s/n» → vacío; números con coma o punto, redondeados a 2 decimales. */
export function normalizeGradeText(raw: string): string {
  const value = cleanCellText(raw);
  if (!value || /^[-–—_.]+$/.test(value) || /^s\/?n$/i.test(value)) return '';
  if (/^(a|au|aus|ause|ausente|ausen)\.?$/i.test(value)) return 'A';
  const numeric = value.replace(',', '.');
  if (/^\d+(\.\d+)?$/.test(numeric)) {
    const rounded = Math.round(Number(numeric) * 100) / 100;
    return String(rounded).replace('.', ',');
  }
  return value;
}

/**
 * Busca en las hojas la fila de encabezados con más columnas reconocidas, relaciona las columnas
 * con las instancias y arma la lista de notas a cargar.
 */
export function mapGradeImport<S extends ImportStudent>(grids: Grid[], evaluations: ImportEvaluation[], students: S[]): GradeImportResult<S> {
  let best: { grid: Grid; headerRow: number; roles: (ColumnRole | null)[]; score: number } | null = null;
  for (const grid of grids) {
    for (let r = 0; r < Math.min(grid.length, 40); r++) {
      const roles = (grid[r] ?? []).map(roleOf);
      const ids = roles.filter(x => x && x.kind !== 'evaluation').length;
      const evals = roles.filter(x => x?.kind === 'evaluation').length;
      if (!ids || !evals) continue;
      const score = ids + evals;
      if (!best || score > best.score) best = { grid, headerRow: r, roles, score };
    }
  }
  if (!best) {
    throw new GradeImportError('No se encontró la tabla de notas: el archivo necesita una columna para reconocer al alumno (Legajo, DNI o Apellido y nombre) y al menos una columna de notas.');
  }

  const { grid, headerRow, roles } = best;
  const headers = grid[headerRow];
  const dataRows = grid.slice(headerRow + 1).map((cells, i) => ({ rowNumber: headerRow + 2 + i, cells }))
    .filter(row => row.cells.some(c => c.trim() !== ''));
  const colOf = (kind: string) => roles.findIndex(x => x?.kind === kind);
  const legajoCol = colOf('legajo');
  const dniCol = colOf('dni');
  const fullNameCol = colOf('fullName');
  const lastNameCol = colOf('lastName');
  const firstNameCol = colOf('firstName');

  // Columnas de notas → instancias: primero por nombre igual; si no, por grupo y orden.
  const regular = evaluations.filter(e => !e.isRecovery && !/iefi|integrador/i.test(e.name));
  const recovery = evaluations.filter(e => e.isRecovery);
  const final = evaluations.filter(e => !e.isRecovery && /iefi|integrador/i.test(e.name));
  const used = new Set<number>();
  const counters = { regular: 0, recovery: 0, final: 0 };
  const columnEvaluation = new Map<number, ImportEvaluation>();
  const unmatchedColumns: string[] = [];
  const hasData = (col: number) => dataRows.some(row => normalizeGradeText(row.cells[col] ?? '') !== '');

  roles.forEach((role, col) => {
    if (role?.kind !== 'evaluation') return;
    const byName = evaluations.find(e => !used.has(e.id) && normalizeHeader(e.name) === normalizeHeader(headers[col]));
    const pool = role.group === 'regular' ? regular : role.group === 'recovery' ? recovery : final;
    counters[role.group]++;
    const position = (role.group === 'final' ? 1 : role.index ?? counters[role.group]) - 1;
    const target = byName ?? (pool[position] && !used.has(pool[position].id) ? pool[position] : undefined);
    if (target) {
      used.add(target.id);
      columnEvaluation.set(col, target);
    } else if (hasData(col)) {
      unmatchedColumns.push(headers[col]);
    }
  });
  if (columnEvaluation.size === 0) {
    throw new GradeImportError('Ninguna columna de notas del archivo coincide con las instancias de esta planilla.');
  }

  // Alumnos: legajo, DNI (solo dígitos, sin ceros adelante) o nombre (mismas palabras, en cualquier orden).
  const digits = (v: string | null | undefined) => (v ?? '').replace(/\D/g, '').replace(/^0+/, '');
  const nameKey = (v: string) => v.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase()
    .replace(/[^a-zñ ]/g, ' ').split(/\s+/).filter(Boolean).sort().join(' ');
  const byLegajo = new Map(students.filter(s => s.legajoNumber).map(s => [String(s.legajoNumber).trim().toLowerCase(), s]));
  const byDni = new Map(students.filter(s => digits(s.dni)).map(s => [digits(s.dni), s]));
  const byName = new Map(students.map(s => [nameKey(s.studentName), s]));

  const grades: GradeImportResult<S>['grades'] = [];
  const unknownRows: GradeImportResult<S>['unknownRows'] = [];
  for (const { rowNumber, cells } of dataRows) {
    const legajo = legajoCol >= 0 ? (cells[legajoCol] ?? '').trim().toLowerCase() : '';
    const dni = dniCol >= 0 ? digits(cells[dniCol]) : '';
    const name = fullNameCol >= 0 ? cells[fullNameCol] ?? ''
      : [lastNameCol >= 0 ? cells[lastNameCol] : '', firstNameCol >= 0 ? cells[firstNameCol] : ''].join(' ');
    const student = (legajo ? byLegajo.get(legajo) : undefined) ?? (dni ? byDni.get(dni) : undefined)
      ?? (name.trim() ? byName.get(nameKey(name)) : undefined);
    const rowGrades = [...columnEvaluation].map(([col, evaluation]) => ({ evaluation, text: normalizeGradeText(cells[col] ?? '') }))
      .filter(x => x.text !== '');
    if (!student) {
      // Filas de totales o pies de página (sin identificación ni notas) no cuentan como error.
      if (legajo || dni || name.trim()) unknownRows.push({ rowNumber, label: name.trim() || dni || legajo });
      continue;
    }
    for (const { evaluation, text } of rowGrades) grades.push({ student, evaluationId: evaluation.id, text });
  }

  const mapping = [...columnEvaluation].map(([col, evaluation]) => ({ column: headers[col], evaluation: evaluation.name }));
  return { grades, mapping, unknownRows, unmatchedColumns };
}

// ── Auxiliares ─────────────────────────────────────────────────────────

function cleanCellText(value: string): string {
  return value.replace(/[   ]/g, ' ').replace(/\s+/g, ' ').trim();
}

function cellText(value: unknown): string {
  if (value == null) return '';
  if (value instanceof Date) return value.toISOString().slice(0, 10);
  if (typeof value === 'number') return String(Math.round(value * 100) / 100);
  if (typeof value === 'object') {
    const v = value as { text?: string; result?: unknown; richText?: { text: string }[]; error?: string };
    if (v.richText) return v.richText.map(part => part.text).join('');
    if (v.text != null) return String(v.text);
    if (v.result != null) return cellText(v.result);
    if (v.error) return '';
  }
  return cleanCellText(String(value));
}

function readAsArrayBuffer(file: Blob): Promise<ArrayBuffer> {
  if (typeof file.arrayBuffer === 'function') return file.arrayBuffer();
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result as ArrayBuffer);
    reader.onerror = () => reject(reader.error);
    reader.readAsArrayBuffer(file);
  });
}
