import { describe, expect, it } from 'vitest';
import { GradesComponent } from './grades.component';
import { StudentGradebook } from '../../core/services/gradebook.service';
import { StudentAcademicProgress } from '../../core/services/student.service';

function gradebook(courseId: number, semester: number, instance: string, weight: number,
  grade: { score: number; isAbsent?: boolean }): StudentGradebook {
  return {
    gradebookId: courseId, courseId, courseCode: `C${courseId}`, courseName: `Materia ${courseId}`,
    academicYear: 2026, semester, status: 'Draft', average: null, resultStatus: null, publishedAt: null,
    evaluations: [{ id: courseId * 10, name: instance, weightPercentage: weight, maximumScore: 10,
      displayOrder: 1, isRecovery: false, evaluationDate: '2026-05-10' }],
    grades: [{ revisionId: 1, evaluationId: courseId * 10, version: 1, notes: null, updatedAt: null, ...grade }]
  };
}

function studentComponent(books: StudentGradebook[], enrollmentSemester: number): GradesComponent {
  const component = new (GradesComponent as unknown as new () => GradesComponent)();
  component.selectedCareerId = 1;
  component.selectedAcademicYear = 1;
  component.myGradebooks = books;
  component.studentProgress = {
    careerId: 1,
    courses: books.map(book => ({
      courseId: book.courseId, code: book.courseCode, name: book.courseName, yearNumber: 1,
      semester: 1, academicStatus: 'InProgress', enrollmentStatus: 'Enrolled', finalGrade: null,
      academicYear: 2026, enrollmentSemester
    }))
  } as StudentAcademicProgress;
  return component;
}

describe('GradesComponent, vista del alumno', () => {
  it('shows grades of a section taught in a semester other than the study plan one', () => {
    const component = studentComponent([gradebook(1, 2, 'Parcial', 50, { score: 7.5 })], 2);
    const [row] = component.studentGradeRows;

    expect(component.myGradeForEvaluation(row, component.studentEvaluationGroups[0]))
      .toEqual({ score: '7,5', date: '10/05/26' });
  });

  it('shares a column between subjects without losing grades, and hides weights that differ', () => {
    const component = studentComponent([
      gradebook(1, 1, 'Primer Parcial', 50, { score: 8 }),
      gradebook(2, 1, 'primer parcial ', 25, { score: 0, isAbsent: true })
    ], 1);
    const groups = component.studentEvaluationGroups;

    expect(groups).toHaveLength(1);
    expect(groups[0].mixedWeights).toBe(true);
    expect(component.studentGradeRows.map(row => component.myGradeForEvaluation(row, groups[0])?.score))
      .toEqual(['8', 'Ausente']);
    expect(component.studentGradeRows.map(row => component.myGradeFor(row, groups[0].label)?.score))
      .toEqual([8, 'Ausente']);
  });
});
