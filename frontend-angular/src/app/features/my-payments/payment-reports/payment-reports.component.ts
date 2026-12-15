import { Component, OnInit, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import Swal from 'sweetalert2';
import { MaterialModule } from '../../../shared/material.module';
import { toIsoDate } from '../../../core/dates/ar-date-adapter';
import { treasuryErrorMessage } from '../../../core/services/treasury.service';
import {
  InstitutionPaymentAccount, PAYMENT_CONCEPTS, PaymentChannel, PaymentConceptType, PaymentReportsService,
  StudentPaymentReport, openBlob, shortDate
} from '../../../core/services/payment-reports.service';

const MAX_FILE_BYTES = 5 * 1024 * 1024;
const ACCEPTED = ['application/pdf', 'image/jpeg', 'image/png'];

/**
 * Alumno: cuentas de la institución para transferir (con copiar), "Informar pago" con su comprobante
 * y la lista de pagos informados o registrados por Tesorería, con su estado.
 */
@Component({
  selector: 'app-student-payment-reports',
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule],
  templateUrl: './payment-reports.component.html',
  styleUrls: ['./payment-reports.component.scss']
})
export class StudentPaymentReportsComponent implements OnInit {
  readonly concepts = PAYMENT_CONCEPTS;
  readonly shortDate = shortDate;
  readonly today = new Date();

  accounts = signal<InstitutionPaymentAccount[]>([]);
  reports = signal<StudentPaymentReport[]>([]);
  loading = signal(true);
  error = signal<string | null>(null);
  copied = signal<string | null>(null);

  showForm = signal(false);
  saving = signal(false);
  formError = signal<string | null>(null);
  form = this.emptyForm();
  file: File | null = null;
  uploadingId = signal<number | null>(null);

  constructor(private readonly payments: PaymentReportsService) {}

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading.set(true);
    forkJoin({ accounts: this.payments.accounts(), reports: this.payments.myReports() }).subscribe({
      next: r => { this.accounts.set(r.accounts); this.reports.set(r.reports); this.loading.set(false); this.error.set(null); },
      error: e => { this.error.set(treasuryErrorMessage(e)); this.loading.set(false); }
    });
  }

  copy(text: string, key: string): void {
    navigator.clipboard?.writeText(text).then(() => {
      this.copied.set(key);
      setTimeout(() => this.copied() === key && this.copied.set(null), 2000);
    });
  }

  openForm(concept?: PaymentConceptType): void {
    this.form = this.emptyForm();
    if (concept) this.form.conceptType = concept;
    this.file = null;
    this.formError.set(null);
    this.showForm.set(true);
  }

  closeForm(): void { this.showForm.set(false); }

  pickFile(input: HTMLInputElement): void {
    const file = input.files?.[0] ?? null;
    input.value = '';
    const problem = fileProblem(file);
    if (problem) { this.formError.set(problem); return; }
    this.formError.set(null);
    this.file = file;
  }

  get valid(): boolean {
    return Number(this.form.amount) > 0 && !!this.form.paidOn
      && (this.form.conceptType !== 'Other' || !!this.form.detail.trim());
  }

  submit(): void {
    if (!this.valid || this.saving()) return;
    this.saving.set(true);
    this.formError.set(null);
    this.payments.report({
      conceptType: this.form.conceptType, detail: this.form.detail.trim() || null, amount: Number(this.form.amount),
      paidOn: toIsoDate(this.form.paidOn)!, channel: this.form.channel, file: this.file
    }).subscribe({
      next: report => {
        this.saving.set(false);
        this.reports.update(list => [report, ...list]);
        this.showForm.set(false);
        Swal.fire({
          icon: 'success', title: 'Pago informado',
          text: report.hasReceipt ? 'Tesorería lo va a verificar.' : 'Recuerde cargar el comprobante para que Tesorería lo verifique.',
          timer: 3000, showConfirmButton: false
        });
      },
      error: e => { this.saving.set(false); this.formError.set(treasuryErrorMessage(e)); }
    });
  }

  attach(report: StudentPaymentReport, input: HTMLInputElement): void {
    const file = input.files?.[0] ?? null;
    input.value = '';
    const problem = fileProblem(file);
    if (problem || !file) { if (problem) Swal.fire('Comprobante', problem, 'warning'); return; }
    this.uploadingId.set(report.id);
    this.payments.attachReceipt(report.id, file).subscribe({
      next: updated => { this.uploadingId.set(null); this.reports.update(list => list.map(r => r.id === updated.id ? updated : r)); },
      error: e => { this.uploadingId.set(null); Swal.fire('Comprobante', treasuryErrorMessage(e), 'error'); }
    });
  }

  view(report: StudentPaymentReport): void {
    this.payments.receipt(report.id).subscribe({ next: openBlob, error: e => Swal.fire('Comprobante', treasuryErrorMessage(e), 'error') });
  }

  stateOf(r: StudentPaymentReport): 'Verified' | 'Pending' | 'MissingReceipt' {
    return r.isVerified ? 'Verified' : r.hasReceipt ? 'Pending' : 'MissingReceipt';
  }

  money(value: number): string {
    return new Intl.NumberFormat('es-AR', { style: 'currency', currency: 'ARS' }).format(value ?? 0);
  }

  private emptyForm() {
    return { conceptType: 'Cooperadora' as PaymentConceptType, detail: '', amount: null as number | null,
      paidOn: new Date() as Date | null, channel: 'Transfer' as PaymentChannel };
  }
}

/** Mismo límite que el backend: PDF, JPG o PNG de hasta 5 MB. */
export function fileProblem(file: File | null): string | null {
  if (!file) return null;
  if (file.size > MAX_FILE_BYTES) return 'El archivo debe pesar hasta 5 MB.';
  if (file.type && !ACCEPTED.includes(file.type)) return 'Suba un PDF, JPG o PNG.';
  return null;
}
