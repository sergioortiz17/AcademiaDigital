import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, map } from 'rxjs';
import { environment } from '../../../environments/environment';

/**
 * Pagos que informa el alumno, cobros que registra Tesorería y cuentas de la institución para
 * transferir. "Verificado" es una marca de Tesorería: no toca las cuotas de Finanzas.
 */
export type PaymentConceptType = 'Cooperadora' | 'Installment' | 'Certificate' | 'Enrollment' | 'Other';
export type PaymentChannel = 'Transfer' | 'Cash';
export type PaymentHistoryState = 'Verified' | 'Pending' | 'MissingReceipt';
export type PaymentHistorySource = 'Report' | 'Certificate';

export const PAYMENT_CONCEPTS: { value: PaymentConceptType; label: string }[] = [
  { value: 'Cooperadora', label: 'Cooperadora' },
  { value: 'Installment', label: 'Cuota' },
  { value: 'Certificate', label: 'Certificado' },
  { value: 'Enrollment', label: 'Inscripción' },
  { value: 'Other', label: 'Otro' }
];

export const PAYMENT_STATE_ES: Record<PaymentHistoryState, string> = {
  Verified: 'Verificado',
  Pending: 'Pendiente de verificar',
  MissingReceipt: 'Sin comprobante'
};

export interface StudentPaymentReport {
  id: number; conceptType: PaymentConceptType; conceptLabel: string; detail: string | null; amount: number;
  paidOn: string; createdAt: string; hasReceipt: boolean; receiptFileName: string | null; receiptUploadedAt: string | null;
  isVerified: boolean; verifiedAt: string | null; channel: PaymentChannel; channelLabel: string; recordedByTreasury: boolean;
}

export interface PaymentHistoryEvent { at: string; label: string; }

export interface PaymentHistoryItem {
  source: PaymentHistorySource; id: number; studentName: string; dni: string | null; conceptLabel: string;
  detail: string | null; amount: number | null; paidOn: string | null; channelLabel: string | null;
  hasReceipt: boolean; receiptFileName: string | null; state: PaymentHistoryState; isVerified: boolean;
  verifiedAt: string | null; verifiedByName: string | null; lastEventAt: string; events: PaymentHistoryEvent[];
}

export interface InstitutionPaymentAccount {
  id: number; label: string; holder: string; bank: string | null; alias: string | null; cbu: string | null;
  notes: string | null; isActive: boolean;
}

export type SaveAccountRequest = Omit<InstitutionPaymentAccount, 'id'>;

export interface ReportPaymentRequest {
  conceptType: PaymentConceptType; detail: string | null; amount: number; paidOn: string; channel: PaymentChannel; file: File | null;
}

export interface RecordCashRequest {
  studentId: number; conceptType: PaymentConceptType; detail: string | null; amount: number; paidOn: string; channel: PaymentChannel;
}

@Injectable({ providedIn: 'root' })
export class PaymentReportsService {
  private readonly base = `${environment.apiServer}v1/payment-reports`;

  constructor(private readonly http: HttpClient) {}

  // ── Alumno ───────────────────────────────────────────────────────
  myReports(): Observable<StudentPaymentReport[]> { return this.http.get<StudentPaymentReport[]>(`${this.base}/me`); }

  report(body: ReportPaymentRequest): Observable<StudentPaymentReport> {
    const form = new FormData();
    form.append('conceptType', body.conceptType);
    if (body.detail) form.append('detail', body.detail);
    form.append('amount', String(body.amount));
    form.append('paidOn', body.paidOn);
    form.append('channel', body.channel);
    if (body.file) form.append('file', body.file, body.file.name);
    return this.http.post<{ report: StudentPaymentReport }>(this.base, form).pipe(map(r => r.report));
  }

  attachReceipt(id: number, file: File): Observable<StudentPaymentReport> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<{ report: StudentPaymentReport }>(`${this.base}/${id}/receipt`, form).pipe(map(r => r.report));
  }

  receipt(id: number): Observable<Blob> { return this.http.get(`${this.base}/${id}/receipt`, { responseType: 'blob' }); }

  // ── Cuentas de la institución ────────────────────────────────────
  accounts(): Observable<InstitutionPaymentAccount[]> { return this.http.get<InstitutionPaymentAccount[]>(`${this.base}/accounts`); }
  createAccount(body: SaveAccountRequest): Observable<InstitutionPaymentAccount> {
    return this.http.post<InstitutionPaymentAccount>(`${this.base}/accounts`, body);
  }
  updateAccount(id: number, body: SaveAccountRequest): Observable<InstitutionPaymentAccount> {
    return this.http.put<InstitutionPaymentAccount>(`${this.base}/accounts/${id}`, body);
  }

  // ── Tesorería ────────────────────────────────────────────────────
  history(search: string): Observable<PaymentHistoryItem[]> {
    const params = search.trim() ? { search: search.trim() } : undefined;
    return this.http.get<PaymentHistoryItem[]>(`${this.base}/history`, { params });
  }

  setVerified(item: Pick<PaymentHistoryItem, 'source' | 'id'>, verified: boolean): Observable<PaymentHistoryItem> {
    return this.http.put<PaymentHistoryItem>(`${this.base}/history/${item.source}/${item.id}/verification`, { verified });
  }

  recordCash(body: RecordCashRequest): Observable<PaymentHistoryItem> {
    return this.http.post<PaymentHistoryItem>(`${this.base}/treasury`, body);
  }
}

/** Fecha AAAA-MM-DD (o ISO) a DD/MM/AAAA. */
export function shortDate(value: string | null): string {
  if (!value) return '';
  const [y, m, d] = value.slice(0, 10).split('-');
  return `${d}/${m}/${y}`;
}

/** Fecha y hora local (DD/MM/AAAA HH:mm) de un instante UTC. */
export function dateTime(value: string | null): string {
  if (!value) return '';
  const date = new Date(value.endsWith('Z') || value.includes('+') ? value : value + 'Z');
  return date.toLocaleString('es-AR', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}

/** Abre un archivo (comprobante) en una pestaña nueva. */
export function openBlob(blob: Blob): void {
  const url = URL.createObjectURL(blob);
  window.open(url, '_blank', 'noopener');
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
