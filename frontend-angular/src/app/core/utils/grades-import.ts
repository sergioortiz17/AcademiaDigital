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
  /** Condición que trae el archivo (columna «Estado» o «Condición»), solo si es final. */
  statuses: { student: S; status: FileStatus }[];
}

/** Condición final de la cursada, con el nombre que usa la planilla. */
export type FileStatus = 'Promoted' | 'Regularized' | 'Failed';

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

/** Tabla de notas del archivo: la hoja, la fila de encabezados y qué es cada columna. */
function findGradeTable(grids: Grid[]): { grid: Grid; headerRow: number; roles: (ColumnRole | null)[] } {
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
  return best;
}

/**
 * Busca en las hojas la fila de encabezados con más columnas reconocidas, relaciona las columnas
 * con las instancias y arma la lista de notas a cargar.
 */
export function mapGradeImport<S extends ImportStudent>(grids: Grid[], evaluations: ImportEvaluation[], students: S[]): GradeImportResult<S> {
  const { grid, headerRow, roles } = findGradeTable(grids);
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
  const statuses: GradeImportResult<S>['statuses'] = [];
  const statusCol = headers.findIndex(h => /^(estado|condicion)$/.test(normalizeHeader(h)));
  for (const { rowNumber, cells } of dataRows) {
    const legajo = legajoCol >= 0 ? (cells[legajoCol] ?? '').trim().toLowerCase() : '';
    const dni = dniCol >= 0 ? digits(cells[dniCol]) : '';
    const name = fullNameCol >= 0 ? cells[fullNameCol] ?? ''
      : [lastNameCol >= 0 ? cells[lastNameCol] : '', firstNameCol >= 0 ? cells[firstNameCol] : ''].join(' ');
    // Por nombre solo si no hay dos DNI distintos: sería otra persona con el mismo nombre.
    const sameName = name.trim() ? byName.get(nameKey(name)) : undefined;
    const student = (legajo ? byLegajo.get(legajo) : undefined) ?? (dni ? byDni.get(dni) : undefined)
      ?? (sameName && !(dni && digits(sameName.dni) && digits(sameName.dni) !== dni) ? sameName : undefined);
    const rowGrades = [...columnEvaluation].map(([col, evaluation]) => ({ evaluation, text: normalizeGradeText(cells[col] ?? '') }))
      .filter(x => x.text !== '');
    if (!student) {
      // Filas de totales o pies de página (sin identificación ni notas) no cuentan como error.
      if (legajo || dni || name.trim()) unknownRows.push({ rowNumber, label: name.trim() || dni || legajo });
      continue;
    }
    for (const { evaluation, text } of rowGrades) grades.push({ student, evaluationId: evaluation.id, text });
    const status = statusCol >= 0 ? fileStatus(cells[statusCol] ?? '') : null;
    if (status) statuses.push({ student, status });
  }

  const mapping = [...columnEvaluation].map(([col, evaluation]) => ({ column: headers[col], evaluation: evaluation.name }));
  return { grades, mapping, unknownRows, unmatchedColumns, statuses };
}

function fileStatus(text: string): FileStatus | null {
  const value = normalizeHeader(text);
  if (/^promocion/.test(value)) return 'Promoted';
  if (/^regular/.test(value)) return 'Regularized';
  if (/^libre/.test(value)) return 'Failed';
  return null;
}

// ── Importación directa (el archivo dice qué materia es y qué instancias tiene) ──

/** Columna de notas con al menos un dato, y su lugar dentro de su grupo (IEv3 → 3). */
export interface GradeFileColumn { header: string; group: 'regular' | 'recovery' | 'final'; position: number; }

export interface GradeFileInfo {
  career: string;
  course: string;
  division: string;
  academicYear: number | null;
  columns: GradeFileColumn[];
}

/** Datos del encabezado («Unidad Curricular: …», «Ciclo Lectivo: …») y columnas que traen notas. */
export function describeGradeFile(grids: Grid[]): GradeFileInfo {
  const { grid, headerRow, roles } = findGradeTable(grids);
  const titles = grid.slice(0, headerRow).flat();
  const titled = (label: RegExp): string => {
    const cell = titles.find(c => label.test(c));
    return cell ? cell.replace(label, '').trim() : '';
  };
  const counters = { regular: 0, recovery: 0, final: 0 };
  const columns: GradeFileColumn[] = [];
  roles.forEach((role, col) => {
    if (role?.kind !== 'evaluation') return;
    counters[role.group]++;
    if (!grid.slice(headerRow + 1).some(cells => normalizeGradeText(cells[col] ?? '') !== '')) return;
    columns.push({
      header: grid[headerRow][col], group: role.group,
      position: role.group === 'final' ? 1 : role.index ?? counters[role.group]
    });
  });
  const year = titled(/^(ciclo|año) lectivo:/i).match(/\d{4}/);
  return {
    career: titled(/^carrera:/i),
    course: titled(/^(unidad curricular|materia|asignatura|espacio curricular):/i).replace(/\([^)]*\)\s*$/, '').trim(),
    division: titled(/^curso:/i),
    academicYear: year ? Number(year[0]) : null,
    columns
  };
}

/** Palabras que identifican un nombre, sin tildes, artículos ni plurales: «BASES DE DATOS» = «Base de datos». */
function nameWords(name: string): string[] {
  const skip = new Set(['de', 'del', 'la', 'las', 'el', 'los', 'y', 'e', 'a', 'en', 'al']);
  return name.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().split(/[^a-z0-9]+/)
    .filter(w => w && !skip.has(w)).map(w => (w.length > 3 ? w.replace(/s$/, '') : w));
}

export function sameCourseName(a: string, b: string): boolean {
  const x = nameWords(a).join(' ');
  return x !== '' && x === nameWords(b).join(' ');
}

/** El nombre de la carrera del sistema está contenido en el del archivo («Técnico Superior en …»). */
export function careerMatches(fileCareer: string, career: string): boolean {
  const file = new Set(nameWords(fileCareer));
  const words = nameWords(career);
  return words.length > 0 && words.every(w => file.has(w));
}

export interface PlannedEvaluation {
  /** Id real si ya existe; negativo si hay que crearla. */
  id: number;
  name: string;
  isRecovery: boolean;
  maximumScore: number;
  evaluationDate: string | null;
}

/**
 * Instancias que necesita la planilla para recibir el archivo: conserva las actuales y agrega las
 * que falten (y las mínimas que exige el sistema: 4 si es anual, 2 si es cuatrimestral).
 */
export function planEvaluations(columns: GradeFileColumn[], current: PlannedEvaluation[], isAnnual: boolean):
  { evaluations: PlannedEvaluation[]; added: string[] } {
  const evaluations = current.map(e => ({ ...e }));
  const added: string[] = [];
  const isFinal = (e: PlannedEvaluation) => !e.isRecovery && /iefi|integrador/i.test(e.name);
  const groupOf = (e: PlannedEvaluation) => e.isRecovery ? 'recovery' : isFinal(e) ? 'final' : 'regular';
  const count = (group: string) => evaluations.filter(e => groupOf(e) === group).length;
  const add = (group: GradeFileColumn['group']) => {
    const taken = new Set(evaluations.map(e => normalizeHeader(e.name)));
    let n = count(group) + 1;
    const label = () => group === 'final' ? 'IEFI' : `${group === 'recovery' ? 'Rec' : 'IEv'}${n}`;
    while (group !== 'final' && taken.has(normalizeHeader(label()))) n++;
    const item: PlannedEvaluation = {
      id: -(added.length + 1), name: label(), isRecovery: group === 'recovery', maximumScore: 10, evaluationDate: null
    };
    // Orden de la planilla: instancias, recuperatorios, IEFI.
    const rank = { regular: 0, recovery: 1, final: 2 };
    let at = evaluations.length;
    while (at > 0 && rank[groupOf(evaluations[at - 1])] > rank[group]) at--;
    evaluations.splice(at, 0, item);
    added.push(item.name);
  };
  const byName = new Set(current.map(e => normalizeHeader(e.name)));
  for (const column of columns) {
    if (byName.has(normalizeHeader(column.header))) continue;
    while (count(column.group) < column.position) add(column.group);
  }
  // Una planilla que ya existe y no necesita cambios se deja como está.
  if (current.length === 0 || added.length > 0) {
    while (evaluations.filter(e => !e.isRecovery).length < (isAnnual ? 4 : 2)) add('regular');
  }
  return { evaluations, added };
}

export interface CurrentGrade { score: number | null; isAbsent: boolean; }
export interface ReadyGrade<S> { student: S; evaluationId: number; score: number; isAbsent: boolean; replaces: boolean; }

/**
 * Separa lo que se puede guardar de lo que el servidor rechazaría: valores que no son notas y
 * recuperatorios de quien no tiene instancias desaprobadas. Las notas iguales a las ya guardadas
 * no se repiten, así se puede subir el mismo archivo dos veces.
 */
export function prepareGrades<S>(result: GradeImportResult<S>, evaluations: PlannedEvaluation[],
  current: (student: S, evaluationId: number) => CurrentGrade | null): {
    ready: ReadyGrade<S>[]; unchanged: number;
    rejected: { student: S; evaluation: string; text: string; reason: string }[];
  } {
  const ready: ReadyGrade<S>[] = [];
  const rejected: { student: S; evaluation: string; text: string; reason: string }[] = [];
  let unchanged = 0;
  const regular = evaluations.filter(e => !e.isRecovery);
  const recoveries = evaluations.filter(e => e.isRecovery);
  const byStudent = new Map<S, Map<number, string>>();
  for (const g of result.grades) {
    if (!byStudent.has(g.student)) byStudent.set(g.student, new Map());
    byStudent.get(g.student)!.set(g.evaluationId, g.text);
  }
  for (const [student, texts] of byStudent) {
    const parsed = new Map<number, CurrentGrade>();
    for (const evaluation of evaluations) {
      const text = texts.get(evaluation.id);
      if (text == null) continue;
      const value = parseGradeInput(text, evaluation.maximumScore);
      if (value.kind === 'invalid') rejected.push({ student, evaluation: evaluation.name, text, reason: value.reason });
      else if (value.kind !== 'empty') {
        parsed.set(evaluation.id, value.kind === 'absent' ? { score: 0, isAbsent: true } : { score: value.score, isAbsent: false });
      }
    }
    const failed = regular.filter(e => {
      const grade = parsed.get(e.id) ?? current(student, e.id);
      return !!grade && (grade.isAbsent || (grade.score != null && grade.score / e.maximumScore * 10 <= 4));
    }).length;
    for (const evaluation of evaluations) {
      const grade = parsed.get(evaluation.id);
      if (!grade) continue;
      if (evaluation.isRecovery && failed < recoveries.indexOf(evaluation) + 1) {
        // Un «AUS» en un recuperatorio que no correspondía no es una nota: se omite sin avisar.
        if (!grade.isAbsent) {
          rejected.push({
            student, evaluation: evaluation.name, text: texts.get(evaluation.id)!,
            reason: 'No le corresponde: no tiene suficientes instancias desaprobadas o ausentes.'
          });
        }
        continue;
      }
      const saved = current(student, evaluation.id);
      const hasSaved = !!saved && (saved.isAbsent || saved.score != null);
      if (hasSaved && saved!.isAbsent === grade.isAbsent && (grade.isAbsent || saved!.score === grade.score)) { unchanged++; continue; }
      ready.push({ student, evaluationId: evaluation.id, score: grade.score ?? 0, isAbsent: grade.isAbsent, replaces: hasSaved });
    }
  }
  return { ready, unchanged, rejected };
}

/**
 * Interpreta lo que escribe el docente en una celda: vacío, "A" (ausente) o un número con coma
 * o punto decimal dentro del rango de la instancia.
 */
export function parseGradeInput(text: string, maximumScore: number):
  { kind: 'empty' } | { kind: 'absent' } | { kind: 'score'; score: number } | { kind: 'invalid'; reason: string } {
  const value = (text ?? '').trim();
  if (!value) return { kind: 'empty' };
  if (/^a(usente)?$/i.test(value)) return { kind: 'absent' };
  if (!/^\d+([.,]\d{1,2})?$/.test(value)) return { kind: 'invalid', reason: 'Use un número (por ejemplo 7 o 7,5) o A para ausente.' };
  const score = Number(value.replace(',', '.'));
  if (score < 0 || score > maximumScore) return { kind: 'invalid', reason: `La nota debe estar entre 0 y ${maximumScore}.` };
  return { kind: 'score', score };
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
