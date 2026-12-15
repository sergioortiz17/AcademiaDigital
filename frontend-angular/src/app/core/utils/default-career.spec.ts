import { describe, expect, it } from 'vitest';
import { pickDefaultCareer } from './default-career';

describe('pickDefaultCareer', () => {
  const name = (c: { name: string }) => c.name;
  it('elige Desarrollo de Software aunque no sea la primera (con o sin tildes y mayúsculas)', () => {
    expect(pickDefaultCareer([{ name: 'Enfermería' }, { name: 'Tecnicatura en DESARROLLO DE SOFTWARE' }], name)?.name)
      .toBe('Tecnicatura en DESARROLLO DE SOFTWARE');
  });
  it('si no está, la primera; sin carreras, ninguna', () => {
    expect(pickDefaultCareer([{ name: 'Turismo' }], name)?.name).toBe('Turismo');
    expect(pickDefaultCareer([], name)).toBeUndefined();
  });
});
