import { describe, expect, it } from 'vitest';
import * as ExcelJS from 'exceljs';
import { GradeImportError, mapGradeImport, normalizeGradeText, readDelimited, readSpreadsheet } from './grades-import';

const EVALUATIONS = [
  { id: 11, name: '1er Parcial', isRecovery: false },
  { id: 12, name: '2do Parcial', isRecovery: false },
  { id: 13, name: 'Recuperatorio', isRecovery: true },
  { id: 14, name: 'IEFI', isRecovery: false }
];
const STUDENTS = [
  { legajoNumber: '2026-00010', dni: '30111222', studentName: 'Ana Pérez' },
  { legajoNumber: '2026-00011', dni: '30.333.444', studentName: 'Juan Gómez' },
  { legajoNumber: '2026-00012', dni: '', studentName: 'Lucía Fernández' }
];

/** Misma estructura que la «PLANILLA DE CALIFICACIONES» que exporta el sistema provincial (.xls en HTML). */
const PROVINCIAL_HTML = `﻿<html xmlns:x='urn:schemas-microsoft-com:office:excel'><body><table>
<tr><td colspan='12'>PLANILLA DE CALIFICACIONES</td></tr>
<tr><td colspan='6'>Carrera: TÉCNICO SUPERIOR</td><td colspan='6'>Ciclo Lectivo: 2026</td></tr>
<tr><td colspan='12'></td></tr>
<tr><th colspan='4'>Estudiante</th><th colspan='6'>Calificaciones</th><th colspan='2'>Final</th></tr>
<tr><th>Nro Doc.</th><th>Sexo</th><th>Apellido</th><th>Nombres</th><th>IEv1</th><th>IEv2</th><th>IEv3</th><th>Rec1</th><th>Rec2</th><th>IEFI</th><th>Estado</th><th>Examen</th></tr>
<tr><td>30111222</td><td>F</td><td>PÉREZ</td><td>ANA</td><td>8</td><td>AUS</td><td></td><td>7</td><td></td><td>9</td><td>REGULAR</td><td></td></tr>
<tr><td>30333444</td><td>M</td><td>GÓMEZ</td><td>JUAN</td><td>2</td><td>6,5</td><td></td><td>AUS</td><td></td><td></td><td>LIBRE</td><td></td></tr>
<tr><td>99999999</td><td>M</td><td>OTRO</td><td>ALUMNO</td><td>5</td><td></td><td></td><td></td><td></td><td></td><td>LIBRE</td><td></td></tr>
<tr><td>11222333</td><td>F</td><td>FERNÁNDEZ</td><td>LUCÍA</td><td>9</td><td></td><td>7</td><td></td><td></td><td></td><td>INSCRIPTO</td><td></td></tr>
</table></body></html>`;

const blobOf = (content: string | ArrayBuffer) => new Blob([content]);

describe('normalizeGradeText', () => {
  it('reconoce ausentes, vacíos y números con coma o punto', () => {
    expect(normalizeGradeText('AUS')).toBe('A');
    expect(normalizeGradeText('Ausente')).toBe('A');
    expect(normalizeGradeText(' - ')).toBe('');
    expect(normalizeGradeText('7.50')).toBe('7,5');
    expect(normalizeGradeText('6,333')).toBe('6,33');
    expect(normalizeGradeText('10')).toBe('10');
  });
});

describe('importación de la planilla del sistema provincial (.xls en HTML)', () => {
  it('lee el HTML, encuentra los encabezados y relaciona IEv/Rec/IEFI con las instancias', async () => {
    const grids = await readSpreadsheet(blobOf(PROVINCIAL_HTML));
    const result = mapGradeImport(grids, EVALUATIONS, STUDENTS);

    expect(result.mapping).toEqual([
      { column: 'IEv1', evaluation: '1er Parcial' },
      { column: 'IEv2', evaluation: '2do Parcial' },
      { column: 'Rec1', evaluation: 'Recuperatorio' },
      { column: 'IEFI', evaluation: 'IEFI' }
    ]);
    // IEv3 tiene una nota pero la planilla tiene solo dos parciales.
    expect(result.unmatchedColumns).toEqual(['IEv3']);
    // El DNI del archivo coincide aunque en la planilla tenga puntos; Lucía (sin DNI) se reconoce por nombre.
    const text = (dni: string | null, id: number) => result.grades.find(g => g.student.dni === dni && g.evaluationId === id)?.text;
    expect(text('30111222', 11)).toBe('8');
    expect(text('30111222', 12)).toBe('A');
    expect(text('30111222', 13)).toBe('7');
    expect(text('30111222', 14)).toBe('9');
    expect(text('30.333.444', 12)).toBe('6,5');
    expect(text('30.333.444', 13)).toBe('A');
    expect(text('', 11)).toBe('9');
    // Estado y Examen no se cargan como notas.
    expect(result.grades.every(g => [11, 12, 13, 14].includes(g.evaluationId))).toBe(true);
    expect(result.unknownRows.map(r => r.label)).toEqual(['OTRO ALUMNO']);
  });
});

describe('otros formatos', () => {
  it('lee un .xlsx con título arriba, en la segunda hoja y con nombres de columna propios', async () => {
    const workbook = new ExcelJS.Workbook();
    workbook.addWorksheet('Portada').addRow(['Notas del curso']);
    const sheet = workbook.addWorksheet('Notas');
    sheet.addRow(['Planilla 2026']);
    sheet.addRow([]);
    sheet.addRow(['N° Legajo', 'Apellido y nombre', 'Primer parcial', 'Segundo parcial', 'Recuperatorio 1', 'Promedio']);
    sheet.addRow(['2026-00010', 'Pérez Ana', 7.5, 4, 8, 6.5]);
    sheet.addRow(['2026-00012', 'Fernández, Lucía', 'aus', 9, null, 9]);
    const buffer = await workbook.xlsx.writeBuffer();

    const result = mapGradeImport(await readSpreadsheet(blobOf(buffer as ArrayBuffer)), EVALUATIONS, STUDENTS);
    expect(result.mapping.map(m => m.evaluation)).toEqual(['1er Parcial', '2do Parcial', 'Recuperatorio']);
    expect(result.grades.map(g => `${g.student.legajoNumber}:${g.evaluationId}:${g.text}`)).toEqual([
      '2026-00010:11:7,5', '2026-00010:12:4', '2026-00010:13:8', '2026-00012:11:A', '2026-00012:12:9'
    ]);
  });

  it('lee un CSV con punto y coma (Excel en español) y usa los nombres exactos de las instancias', async () => {
    const csv = 'DNI;Alumno;1er Parcial;IEFI\r\n30111222;Ana Pérez;10;8\r\n30333444;Juan Gómez;;7\r\n';
    expect(readDelimited(csv)[1]).toEqual(['30111222', 'Ana Pérez', '10', '8']);
    const result = mapGradeImport(await readSpreadsheet(blobOf(csv)), EVALUATIONS, STUDENTS);
    expect(result.grades.map(g => `${g.student.dni}:${g.evaluationId}:${g.text}`)).toEqual([
      '30111222:11:10', '30111222:14:8', '30.333.444:14:7'
    ]);
  });

  it('explica qué falta si el archivo no tiene una tabla de notas', async () => {
    await expect(readSpreadsheet(blobOf('hola;mundo\n1;2')).then(g => mapGradeImport(g, EVALUATIONS, STUDENTS)))
      .rejects.toBeInstanceOf(GradeImportError);
  });

  it('avisa cómo convertir un Excel 97-2003 binario', async () => {
    const ole = new Uint8Array([0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1]);
    await expect(readSpreadsheet(new Blob([ole]))).rejects.toThrow(/Guardar como/);
  });
});
