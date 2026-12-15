import { describe, expect, it } from 'vitest';
import {
  careerMatches, describeGradeFile, mapGradeImport, PlannedEvaluation, planEvaluations, prepareGrades, readSpreadsheet, sameCourseName
} from './grades-import';

const HEAD = ['Nro Doc.', 'Sexo', 'Apellido', 'Nombres', 'IEv1', 'IEv2', 'IEv3', 'IEv4', 'IEv5', 'Rec1', 'Rec2', 'Rec3', 'IEFI', 'Estado', 'Examen'];
const ROWS = [
  ['30000001', 'F', 'UNO', 'ANA', '8', '9', '8', '8', '', '', '', '', '10', 'PROMOCIONADO', ''],
  ['30000002', 'M', 'DOS', 'JUAN', '2', 'AUS', '7', '8', '', '5', '10', '', '', 'REGULAR', ''],
  // Rec1 cargado sin ninguna instancia desaprobada: el servidor lo rechazaría.
  ['30000003', 'F', 'TRES', 'EVA', '8', '6', '8', '9', '', '9', '', '', '9', 'PROMOCIONADO', ''],
  ['30000004', 'M', 'CUATRO', 'LUIS', 'AUS', 'AUS', 'AUS', 'AUS', '', 'AUS', 'AUS', '', '', 'LIBRE', ''],
  ['30000009', 'M', 'AFUERA', 'SOL', '5', '5', '5', '5', '', '', '', '', '', 'LIBRE', '']
];
const HTML = `﻿<html><body><table>
<tr><th colspan='15'>PLANILLA DE CALIFICACIONES - NIVEL SUPERIOR</th></tr>
<tr><td colspan='8'>Carrera: TÉCNICO SUPERIOR EN DESARROLLO DE SOFTWARE (2023)</td><td colspan='7'>Plan de Estudio: X (166/23)</td></tr>
<tr><td colspan='5'>Curso: PRIMER AÑO "A   " VESPERTINO</td><td colspan='5'>Unidad Curricular: BASES DE DATOS  (ASIGNATURA)</td><td colspan='5'>Ciclo Lectivo: 2026</td></tr>
<tr><td colspan='15'></td></tr>
<tr>${HEAD.map(h => `<th>${h}</th>`).join('')}</tr>
${ROWS.map(r => `<tr>${r.map(c => `<td>${c}</td>`).join('')}</tr>`).join('')}
</table></body></html>`;
const STUDENTS = ['Ana Uno', 'Juan Dos', 'Eva Tres', 'Luis Cuatro'].map((studentName, i) => ({
  legajoNumber: null, dni: `3000000${i + 1}`, studentName
}));
const grids = () => readSpreadsheet(new Blob([HTML]));
const evaluation = (id: number, name: string, isRecovery = false): PlannedEvaluation =>
  ({ id, name, isRecovery, maximumScore: 10, evaluationDate: null });

describe('importación directa de la planilla', () => {
  it('lee del encabezado la materia, la carrera y el ciclo, y solo las columnas con datos', async () => {
    const info = describeGradeFile(await grids());
    expect(info.course).toBe('BASES DE DATOS');
    expect(info.academicYear).toBe(2026);
    expect(info.columns.map(c => c.header)).toEqual(['IEv1', 'IEv2', 'IEv3', 'IEv4', 'Rec1', 'Rec2', 'IEFI']);
    expect(sameCourseName(info.course, 'Base de datos')).toBe(true);
    expect(sameCourseName(info.course, 'Base de datos II')).toBe(false);
    expect(careerMatches(info.career, 'Desarrollo de Software')).toBe(true);
    expect(careerMatches(info.career, 'Enfermería')).toBe(false);
  });

  it('arma la planilla nueva con las instancias del archivo', async () => {
    const { columns } = describeGradeFile(await grids());
    expect(planEvaluations(columns, [], true).added).toEqual(['IEv1', 'IEv2', 'IEv3', 'IEv4', 'Rec1', 'Rec2', 'IEFI']);
  });

  it('a una planilla existente solo le agrega lo que falta, antes de los recuperatorios', async () => {
    const { columns } = describeGradeFile(await grids());
    const current = [evaluation(1, '1era Instancia'), evaluation(2, '2da Instancia'), evaluation(3, '3era Instancia'),
      evaluation(4, 'Recuperación 1', true), evaluation(5, 'Recuperación 2', true), evaluation(6, 'IEFI')];
    const plan = planEvaluations(columns, current, true);
    expect(plan.added).toEqual(['IEv4']);
    expect(plan.evaluations.map(e => e.name)).toEqual([
      '1era Instancia', '2da Instancia', '3era Instancia', 'IEv4', 'Recuperación 1', 'Recuperación 2', 'IEFI']);
    const again = planEvaluations(columns, plan.evaluations, true);
    expect(again.added).toEqual([]);
  });

  it('completa el mínimo de instancias que exige una materia anual', () => {
    const columns = [{ header: 'IEv1', group: 'regular' as const, position: 1 }];
    expect(planEvaluations(columns, [], true).added).toHaveLength(4);
    expect(planEvaluations(columns, [], false).added).toHaveLength(2);
  });

  it('separa las notas que el servidor rechazaría y no repite las ya guardadas', async () => {
    const g = await grids();
    const { evaluations } = planEvaluations(describeGradeFile(g).columns, [], true);
    const result = mapGradeImport(g, evaluations, STUDENTS);
    const first = prepareGrades(result, evaluations, () => null);
    expect(first.rejected.map(r => `${r.student.studentName} ${r.evaluation} ${r.text}`)).toEqual(['Eva Tres Rec1 9']);
    // Ana 5, Juan 6, Eva 5 (sin Rec1) y Luis 6.
    expect(first.ready).toHaveLength(22);
    expect(first.ready.filter(r => r.isAbsent)).toHaveLength(7);
    expect(result.unknownRows.map(r => r.label)).toEqual(['AFUERA SOL']);
    expect(result.statuses.map(s => s.status)).toEqual(['Promoted', 'Regularized', 'Promoted', 'Failed']);

    const saved = (student: unknown, id: number) => first.ready.find(r => r.student === student && r.evaluationId === id) ?? null;
    const second = prepareGrades(result, evaluations, saved);
    expect(second.ready).toHaveLength(0);
    expect(second.unchanged).toBe(22);
  });

  it('no carga notas a otra persona con el mismo nombre y distinto DNI', async () => {
    const g = await grids();
    const { evaluations } = planEvaluations(describeGradeFile(g).columns, [], true);
    const result = mapGradeImport(g, evaluations, [{ legajoNumber: null, dni: '99999999', studentName: 'Ana Uno' }]);
    expect(result.grades).toEqual([]);
  });
});
