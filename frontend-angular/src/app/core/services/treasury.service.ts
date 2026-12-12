import { HttpClient, HttpErrorResponse, HttpHeaders, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';

/**
 * Tesorería (servicio de Finanzas). El navegador nunca habla con Finanzas: todo pasa por
 * /api/v1/treasury del backend, que controla la sesión y el permiso.
 */
export type DebtStatus = 'Pending' | 'PartiallyPaid' | 'Paid' | 'Cancelled';
export type PaymentStatus = 'Draft' | 'PendingReconciliation' | 'Confirmed' | 'Rejected' | 'Reversed';

export interface FinancialConcept { id: number; code: string; name: string; description: string | null; isActive: boolean; }
export interface FinancialRate {
  id: number; conceptId: number; careerId: number; academicYear: number; studentCondition: string | null;
  amount: number; surchargePercentage: number; isActive: boolean;
}
export interface BillingPlanItem { id: number; conceptId: number; installmentNumber: number; dueDate: string; }
export interface BillingPlan {
  id: number; name: string; careerId: number; academicYear: number; currency: string; isActive: boolean; items: BillingPlanItem[];
}
export interface StudentDebt {
  publicId: string; studentId: number; conceptName: string; installmentNumber: number; dueDate: string; currency: string;
  baseAmount: number; surchargeAmount: number; discountAmount: number; totalAmount: number; paidAmount: number;
  outstandingAmount: number; status: DebtStatus; appliedBenefitName: string | null;
}
export interface PaymentMethod { id: number; code: string; name: string; kind: string; requiresReconciliation: boolean; }
export interface Receipt {
  publicId: string; receiptNumber: string; paymentPublicId: string; amount: number; currency: string;
  issuedAt: string; paymentMethodName: string; status: string;
}
export interface Payment {
  publicId: string; studentId: number; studentName: string; method: PaymentMethod; currency: string; amount: number;
  status: PaymentStatus; externalReference: string | null; notes: string | null; createdAt: string;
  confirmedAt: string | null; receipt: Receipt | null;
}
export interface TreasuryStudent {
  id: number; fullName: string; dni: string | null; legajoNumber: string; status: string; careerName: string;
}
export interface TreasuryStudentCareer { studentCareerId: number; careerId: number; careerName: string; isActive: boolean; }
export interface DebtSummary { studentId: number; totalOwed: number; overdueCount: number; }

export const DEBT_STATUS_ES: Record<DebtStatus, string> = {
  Pending: 'Pendiente', PartiallyPaid: 'Pago parcial', Paid: 'Pagada', Cancelled: 'Anulada'
};
export const PAYMENT_STATUS_ES: Record<PaymentStatus, string> = {
  Draft: 'Sin confirmar', PendingReconciliation: 'A conciliar', Confirmed: 'Confirmado', Rejected: 'Rechazado', Reversed: 'Revertido'
};

/** Mensajes de Finanzas (en inglés) traducidos a algo que se entienda en la pantalla. */
export function treasuryErrorMessage(error: unknown): string {
  const http = error as HttpErrorResponse;
  if (http?.status === 0) return 'No se pudo conectar con el servidor. Revise su conexión e intente de nuevo.';
  const raw: string = http?.error?.msg ?? http?.error?.message ?? http?.error?.title ?? '';
  const known: [RegExp, string][] = [
    [/already generated/i, 'Este alumno ya tiene generadas las cuotas de ese plan.'],
    [/No active rate/i, 'Falta cargar el arancel de algún concepto del plan para esa carrera y año.'],
    [/billing plan not found/i, 'El plan de cobro no existe o no está activo.'],
    [/exceeds|greater than.*outstanding|outstanding/i, 'El importe supera el saldo de la cuota.'],
    [/allocation/i, 'El importe del pago tiene que ser igual a la suma de lo imputado a las cuotas.'],
    [/already exists|duplicate/i, 'Ya existe un registro con esos datos.'],
    [/Admin only|forbidden/i, 'No tiene permiso para esta operación.']
  ];
  for (const [pattern, message] of known) if (pattern.test(raw)) return message;
  if (http?.status === 503 || http?.status === 504) return raw || 'Tesorería no está disponible en este momento.';
  if (http?.status === 403) return 'No tiene permiso para esta operación.';
  if (http?.status === 404) return 'No se encontró lo que buscaba.';
  if (http?.error?.errors) return 'Revise los datos cargados: hay campos con valores no válidos.';
  // Los mensajes propios del backend ya vienen en español; los de Finanzas (en inglés) no se muestran tal cual.
  return /[áéíóúñ¿¡]|^(No |La |El |Tesorer|Ya |Otra )/.test(raw) ? raw : 'No se pudo completar la operación. Intente de nuevo.';
}

function newKey(): string {
  return (globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(36).slice(2)}`);
}

@Injectable({ providedIn: 'root' })
export class TreasuryService {
  private readonly base = `${environment.apiServer}v1/treasury`;
  private readonly admin = `${this.base}/admin`;

  constructor(private readonly http: HttpClient) {}

  // ── Configuración ────────────────────────────────────────────────
  getConcepts(): Observable<FinancialConcept[]> { return this.http.get<FinancialConcept[]>(`${this.admin}/finance/concepts`); }
  createConcept(body: { code: string; name: string; description: string | null }): Observable<FinancialConcept> {
    return this.http.post<FinancialConcept>(`${this.admin}/finance/concepts`, body);
  }
  getRates(): Observable<FinancialRate[]> { return this.http.get<FinancialRate[]>(`${this.admin}/finance/rates`); }
  createRate(body: { conceptId: number; careerId: number; academicYear: number; amount: number; surchargePercentage: number; studentCondition: null }): Observable<FinancialRate> {
    return this.http.post<FinancialRate>(`${this.admin}/finance/rates`, { ...body, isActive: true });
  }
  getPlans(): Observable<BillingPlan[]> { return this.http.get<BillingPlan[]>(`${this.admin}/finance/plans`); }
  createPlan(body: { name: string; careerId: number; academicYear: number; items: { conceptId: number; installmentNumber: number; dueDate: string }[] }): Observable<BillingPlan> {
    return this.http.post<BillingPlan>(`${this.admin}/finance/plans`, body);
  }
  getPaymentMethods(): Observable<PaymentMethod[]> { return this.http.get<PaymentMethod[]>(`${this.admin}/finance/payment-methods`); }

  // ── Alumnos ──────────────────────────────────────────────────────
  searchStudents(search: string): Observable<TreasuryStudent[]> {
    return this.http.get<TreasuryStudent[]>(`${this.base}/students`, { params: new HttpParams().set('search', search) });
  }
  getStudentCareers(studentId: number): Observable<TreasuryStudentCareer[]> {
    return this.http.get<TreasuryStudentCareer[]>(`${this.base}/students/${studentId}/careers`);
  }
  generateDebts(body: { studentId: number; studentCareerId: number; billingPlanId: number; academicYear: number }): Observable<{ generatedDebtCount: number; totalAmount: number }> {
    return this.http.post<{ generatedDebtCount: number; totalAmount: number }>(`${this.base}/debts/generate`, body,
      { headers: new HttpHeaders({ 'Idempotency-Key': newKey() }) });
  }
  getStudentDebts(studentId: number): Observable<StudentDebt[]> {
    return this.http.get<{ debts: StudentDebt[] }>(`${this.admin}/finance/students/${studentId}/debts`).pipe(map(r => r.debts ?? []));
  }
  getStudentSummary(studentId: number): Observable<DebtSummary> {
    return this.http.get<DebtSummary>(`${this.admin}/finance/students/${studentId}/debts/summary`);
  }
  getStudentPayments(studentId: number): Observable<Payment[]> {
    return this.http.get<Payment[]>(`${this.admin}/payments`, { params: new HttpParams().set('studentId', studentId) });
  }

  /** Registra el pago y lo confirma (emite el comprobante). */
  registerPayment(body: {
    studentId: number; studentName: string; studentDni: string; paymentMethodId: number; amount: number;
    externalReference: string | null; notes: string | null; allocations: { debtPublicId: string; amount: number }[];
  }): Observable<Payment> {
    return this.http.post<Payment>(`${this.admin}/payments`, body, { headers: new HttpHeaders({ 'Idempotency-Key': newKey() }) });
  }
  confirmPayment(publicId: string): Observable<Payment> {
    return this.http.post<Payment>(`${this.admin}/payments/${publicId}/confirm`, {}, { headers: new HttpHeaders({ 'Idempotency-Key': newKey() }) });
  }
  downloadReceipt(publicId: string): Observable<Blob> {
    return this.http.get(`${this.admin}/receipts/${publicId}/download`, { responseType: 'blob' });
  }

  // ── Alumno: su propia cuenta ─────────────────────────────────────
  myDebts(): Observable<StudentDebt[]> {
    return this.http.get<StudentDebt[] | { debts: StudentDebt[] }>(`${this.base}/me/debts`)
      .pipe(map(r => Array.isArray(r) ? r : (r?.debts ?? [])));
  }
  myPayments(): Observable<Payment[]> { return this.http.get<Payment[]>(`${this.base}/me/payments`); }
  downloadMyReceipt(publicId: string): Observable<Blob> {
    return this.http.get(`${this.base}/me/receipts/${publicId}/download`, { responseType: 'blob' });
  }
}

export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
