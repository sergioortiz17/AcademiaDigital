import { describe, expect, it } from 'vitest';
import { defaultCareerId } from './career-flow-map.component';
import { AcademicMapCareer } from '../../../core/services/career.service';

const career = (careerId: number, careerName: string) => ({ careerId, careerName, careerCode: '', plans: [] }) as AcademicMapCareer;

describe('defaultCareerId (Flujo de trabajo)', () => {
  const careers = [career(1, 'Enfermería'), career(2, 'Desarrollo de Software')];

  it('por defecto elige Desarrollo de Software', () => expect(defaultCareerId(careers, null)).toBe(2));
  it('mantiene la carrera elegida si sigue en el mapa', () => expect(defaultCareerId(careers, 1)).toBe(1));
  it('sin Desarrollo de Software elige la primera; sin carreras, ninguna', () => {
    expect(defaultCareerId([career(5, 'Turismo')], 9)).toBe(5);
    expect(defaultCareerId([], null)).toBeNull();
  });
});
