/**
 * Años lectivos que se pueden dar de alta (igual que el servidor): el ciclo en curso, el anterior
 * mientras siga abierto (hasta el 31/03) y el próximo. Evita cursos o comisiones de 2015 por error.
 */
export function allowedAcademicYears(today = new Date()): { min: number; max: number } {
  const year = today.getFullYear();
  const previousStillOpen = today.getMonth() <= 2; // enero a marzo
  return { min: previousStillOpen ? year - 1 : year, max: year + 1 };
}
