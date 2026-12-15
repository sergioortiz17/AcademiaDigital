import { describe, expect, it } from 'vitest';
import { AcademicMapCareer } from '../../../core/services/career.service';
import { scopeMap, layoutFlow } from './flow-layout';

const subject = (id: number, students: number) => ({
  courseSectionId: id, courseId: id, courseName: `Materia ${id}`, semester: 1, isAnnual: false, teacherName: null, studentCount: students, currentStudentCount: Math.min(students, 1)
});
const map: AcademicMapCareer[] = [{
  careerId: 1, careerName: 'Desarrollo de Software', careerCode: 'DS', plans: [{
    planId: 1, name: 'Plan 2023', status: 'Active', isActive: true, studentCount: 5, courses: [
      { divisionId: 10, code: 'DS-1M', name: '', yearNumber: 1, shift: 'Mañana', campusName: 'Sede central', studentCount: 3, subjects: [subject(1, 3), subject(2, 2)], studentIds: [7] },
      { divisionId: 11, code: 'DS-1N', name: '', yearNumber: 1, shift: 'Noche', campusName: 'Sede central', studentCount: 2, subjects: [subject(3, 2)], studentIds: [] }
    ]
  }]
}];

describe('layoutFlow', () => {
  it('sin cursos abiertos dibuja carrera, plan y cursos, sin materias', () => {
    const { nodes, edges } = layoutFlow(map, new Set());
    expect(nodes.map(n => n.kind).sort()).toEqual(['career', 'course', 'course', 'plan']);
    expect(edges).toHaveLength(3);
  });

  it('un curso abierto muestra sus materias a la derecha, con sus alumnos', () => {
    const { nodes } = layoutFlow(map, new Set([10]));
    const subjects = nodes.filter(n => n.kind === 'subject');
    const course = nodes.find(n => n.id === 'course-10')!;
    expect(subjects.map(n => n.students)).toEqual([3, 2]);
    expect(subjects.every(n => n.x > course.x)).toBe(true);
    expect(course.expanded).toBe(true);
  });

  it('el padre queda centrado entre sus hijos', () => {
    const { nodes } = layoutFlow(map, new Set());
    const plan = nodes.find(n => n.kind === 'plan')!;
    const courses = nodes.filter(n => n.kind === 'course');
    const middle = (courses[0].y + courses[1].y) / 2;
    expect(plan.y).toBeCloseTo(middle);
  });
});

describe('scopeMap', () => {
  it('Actuales cuenta en cada materia solo a los alumnos del curso; Histórico, a todos', () => {
    const map: AcademicMapCareer[] = [{ careerId: 1, careerName: 'DS', careerCode: 'DS', plans: [{
      planId: 1, name: 'Plan', status: 'Active', isActive: true, studentCount: 2, courses: [{
        divisionId: 1, code: 'DS-1M', name: '', yearNumber: 1, shift: 'Mañana', campusName: null, studentCount: 2, studentIds: [1, 2],
        subjects: [{ courseSectionId: 5, courseId: 5, courseName: 'Base de datos', semester: 1, isAnnual: false, teacherName: null, studentCount: 6, currentStudentCount: 2 }]
      }]
    }] }];
    const count = (m: AcademicMapCareer[]) => m[0].plans[0].courses[0].subjects[0].studentCount;
    expect(count(scopeMap(map, 'current'))).toBe(2);
    expect(count(scopeMap(map, 'history'))).toBe(6);
    expect(count(map)).toBe(6);
  });
});

