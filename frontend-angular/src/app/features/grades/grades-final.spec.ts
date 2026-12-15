import { describe, expect, it } from 'vitest';
import { GradesComponent } from './grades.component';
import { GradebookEvaluation, StudentGradebook } from '../../core/services/gradebook.service';

const evaluation = (id: number, name: string, isRecovery = false): GradebookEvaluation => ({
  id, name, weightPercentage: isRecovery ? 0 : 33, maximumScore: 10, displayOrder: id, isRecovery, evaluationDate: null
});
const first = evaluation(1, '1er Parcial');
const second = evaluation(2, '2do Parcial');
const recovery = evaluation(3, 'Recuperatorio', true);
const iefi = evaluation(4, 'IEFI');

function teacher(evaluations: GradebookEvaluation[]) {
  const component = new (GradesComponent as unknown as new () => GradesComponent)();
  component.detail = { evaluations } as GradesComponent['detail'];
  return component;
}

function row(component: GradesComponent, scores: [GradebookEvaluation, number][], attendanceBlockReason: string | null = null) {
  const value = { enrollmentId: 1, grades: [], editableGrades: {}, attendanceBlockReason } as unknown as GradesComponent['rows'][number];
  for (const [target, score] of scores) component.updateGradeText(value, target, String(score));
  return value;
}

describe('GradesComponent, IEFI y condición Libre', () => {
  it('disables the IEFI after failing every partial and explains why', () => {
    const component = teacher([first, second, iefi]);
    const failed = row(component, [[first, 2], [second, 4]]);

    expect(component.isGradeEnabled(failed, iefi)).toBe(false);
    expect(component.gradePlaceholder(failed, iefi)).toBe('No rinde');
    expect(component.finalBlockReason(failed)).toBe('Libre: desaprobó todos los parciales.');
  });

  it('keeps the IEFI enabled while a partial is passed or still without grade', () => {
    const component = teacher([first, second, iefi]);

    expect(component.isGradeEnabled(row(component, [[first, 2], [second, 5]]), iefi)).toBe(true);
    expect(component.isGradeEnabled(row(component, [[first, 2]]), iefi)).toBe(true);
  });

  it('waits for the recovery and enables the IEFI once it is passed', () => {
    const component = teacher([first, second, recovery, iefi]);
    const student = row(component, [[first, 2], [second, 3]]);

    expect(component.isGradeEnabled(student, iefi)).toBe(false);
    expect(component.finalBlockReason(student)).toContain('recuperatorio');
    component.updateGradeText(student, recovery, '7');
    expect(component.isGradeEnabled(student, iefi)).toBe(true);
  });

  it('treats a pending recovery as free once the gradebook is closed', () => {
    const component = teacher([first, second, recovery, iefi]);
    component.detail = { ...component.detail!, gradebook: { status: 'Closed' } } as GradesComponent['detail'];

    expect(component.finalBlockReason(row(component, [[first, 2], [second, 3]]))).toBe('Libre: desaprobó todos los parciales.');
  });

  it('blocks by attendance, unless Administration assigned a regular condition', () => {
    const component = teacher([first, second, iefi]);
    const student = row(component, [[first, 9], [second, 9]], 'Libre por asistencia: 50 % (mínimo 75 %).');

    expect(component.isGradeEnabled(student, iefi)).toBe(false);
    student.conditionOverride = { status: 'Regularized', reason: 'Excepción', createdAt: '', createdBy: '' };
    expect(component.isGradeEnabled(student, iefi)).toBe(true);
  });

  it('marks a new IEFI grade as not allowed and only ignores one saved before', () => {
    const component = teacher([first, second, iefi]);
    const student = row(component, [[first, 9], [second, 9], [iefi, 8]], 'Libre por asistencia.');

    expect(component.isGradeNotAllowed(student, iefi)).toBe(true);
    student.grades = [{ revisionId: 1, evaluationId: iefi.id, score: 8, version: 1, notes: null, updatedAt: null }];
    expect(component.isGradeNotAllowed(student, iefi)).toBe(false);
    expect(component.isGradeIgnored(student, iefi)).toBe(true);
  });

  it('tells the student that the IEFI cannot be taken', () => {
    const component = teacher([]);
    const gradebook = {
      evaluations: [first, iefi], grades: [], finalBlockReason: 'Libre: desaprobó todos los parciales.'
    } as unknown as StudentGradebook;
    const studentRow = { gradebook } as Parameters<GradesComponent['myGradeForEvaluation']>[0];

    expect(component.myGradeForEvaluation(studentRow, { label: 'IEFI', evaluation: iefi })?.score).toBe('No rinde');
    expect(component.myGradeForEvaluation(studentRow, { label: first.name, evaluation: first })?.score).toBe('—');
  });
});
