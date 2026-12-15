import { Component, OnInit, computed, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { forkJoin } from 'rxjs';
import Swal from 'sweetalert2';
import { MaterialModule } from '../../shared/material.module';
import { StudentPaymentReportsComponent } from './payment-reports/payment-reports.component';
import { toIsoDate } from '../../core/dates/ar-date-adapter';
import {
  DEBT_STATUS_ES, PAYMENT_STATUS_ES, Payment, StudentDebt, TreasuryService, saveBlob, treasuryErrorMessage
} from '../../core/services/treasury.service';

/** Mis pagos (alumno): cuentas para transferir, pagos informados, cuotas, saldo y comprobantes de Tesorería. */
@Component({
  selector: 'app-my-payments',
  standalone: true,
  imports: [CommonModule, MaterialModule, StudentPaymentReportsComponent],
  templateUrl: './my-payments.component.html',
  styleUrls: ['./my-payments.component.scss']
})
export class MyPaymentsComponent implements OnInit {
  readonly debtStatus = DEBT_STATUS_ES;
  readonly paymentStatus = PAYMENT_STATUS_ES;
  loading = signal(true);
  error = signal<string | null>(null);
  debts = signal<StudentDebt[]>([]);
  payments = signal<Payment[]>([]);
  owed = computed(() => this.debts().filter(d => this.isPayable(d)).reduce((s, d) => s + d.outstandingAmount, 0));
  overdue = computed(() => this.debts().filter(d => this.isOverdue(d)).length);
  nextDue = computed(() => this.debts().find(d => this.isPayable(d)) ?? null);

  constructor(private readonly treasury: TreasuryService) {}

  ngOnInit(): void { this.load(); }

  load(): void {
    this.loading.set(true);
    this.error.set(null);
    forkJoin({ debts: this.treasury.myDebts(), payments: this.treasury.myPayments() }).subscribe({
      next: r => {
        this.debts.set([...r.debts].sort((a, b) => a.dueDate.localeCompare(b.dueDate)));
        this.payments.set([...r.payments].sort((a, b) => b.createdAt.localeCompare(a.createdAt)));
        this.loading.set(false);
      },
      error: e => { this.error.set(treasuryErrorMessage(e)); this.loading.set(false); }
    });
  }

  isPayable(d: StudentDebt): boolean { return d.status === 'Pending' || d.status === 'PartiallyPaid'; }
  isOverdue(d: StudentDebt): boolean { return this.isPayable(d) && d.dueDate.slice(0, 10) < toIsoDate(new Date())!; }

  download(p: Payment): void {
    if (!p.receipt) return;
    this.treasury.downloadMyReceipt(p.receipt.publicId).subscribe({
      next: blob => saveBlob(blob, `comprobante-${p.receipt!.receiptNumber}.pdf`),
      error: e => Swal.fire('Comprobante', treasuryErrorMessage(e), 'error')
    });
  }

  money(value: number): string {
    return new Intl.NumberFormat('es-AR', { style: 'currency', currency: 'ARS' }).format(value ?? 0);
  }

  date(value: string | null): string {
    if (!value) return '';
    const [y, m, d] = value.slice(0, 10).split('-');
    return `${d}/${m}/${y}`;
  }
}
