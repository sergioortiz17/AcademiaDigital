import { describe, expect, it } from 'vitest';
import { allowedAcademicYears } from './academic-cycle';

describe('allowedAcademicYears', () => {
  it('después de marzo permite el año en curso y el próximo, no 2015 ni el anterior', () => {
    expect(allowedAcademicYears(new Date(2026, 11, 12))).toEqual({ min: 2026, max: 2027 });
  });

  it('hasta el 31 de marzo todavía permite el ciclo anterior', () => {
    expect(allowedAcademicYears(new Date(2026, 2, 31))).toEqual({ min: 2025, max: 2027 });
  });
});
