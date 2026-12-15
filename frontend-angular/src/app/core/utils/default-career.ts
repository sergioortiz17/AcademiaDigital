/** Carrera que se muestra por defecto en las pantallas con selector de carrera. */
const DEFAULT_CAREER_NAME = 'desarrollo de software';

const normalize = (text: string) => text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

/** Desarrollo de Software si está en la lista; si no, la primera. */
export function pickDefaultCareer<T>(careers: T[], nameOf: (career: T) => string): T | undefined {
  return careers.find(c => normalize(nameOf(c)).includes(DEFAULT_CAREER_NAME)) ?? careers[0];
}

/** Plan más reciente: el de vigencia más nueva y, si empatan, el de versión más alta. */
export function latestPlan<T extends { effectiveFrom: string; versionNumber: number }>(plans: T[]): T | undefined {
  const time = (plan: T) => Date.parse(plan.effectiveFrom) || 0;
  return [...plans].sort((a, b) => time(b) - time(a) || b.versionNumber - a.versionNumber)[0];
}
