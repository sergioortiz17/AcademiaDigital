import { Component, OnInit, computed, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Subject, Subscription, catchError, debounceTime, distinctUntilChanged, of, switchMap } from 'rxjs';
import { MatCheckboxChange } from '@angular/material/checkbox';
import Swal from 'sweetalert2';
import { MaterialModule } from '../../../../shared/material.module';
import { toIsoDate } from '../../../../core/dates/ar-date-adapter';
import { CertificatesService } from '../../../../core/services/certificates.service';
import { TreasuryService, TreasuryStudent, treasuryErrorMessage } from '../../../../core/services/treasury.service';
import {
  PAYMENT_CONCEPTS, PAYMENT_STATE_ES, PaymentConceptType, PaymentHistoryItem, PaymentReportsService, dateTime, openBlob, shortDate
} from '../../../../core/services/payment-reports.service';

/**
 * Histórico de pagos de los alumnos (Tesorería): lo que informan con su comprobante, los aranceles
 * de certificados y los cobros en efectivo que registra Tesorería, del último evento al primero.
 */
@Component({
  selector: 'app-payment-history',
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule],
  templateUrl: './payment-history.component.html',
  styleUrls: ['./payment-history.component.scss']
})
export class PaymentHistoryComponent implements OnInit {
  readonly concepts = PAYMENT_CONCEPTS;
  readonly stateLabel = PAYMENT_STATE_ES;
  readonly shortDate = shortDate;
  readonly dateTime = dateTime;

  search = '';
  private readonly search$ = new Subject<string>();
  items = signal<PaymentHistoryItem[]>([]);
  loading = signal(true);
  error = signal<string | null>(null);
  expanded = signal<string | null>(null);
  saving = signal<string | null>(null);
  pendingCount = computed(() => this.items().filter(i => !i.isVerified).length);
  missingCount = computed(() => this.items().filter(i => i.state === 'MissingReceipt').length);

  // Registrar cobro en efectivo
  showCash = signal(false);
  studentSearch = '';
  private readonly studentSearch$ = new Subject<string>();
  studentResults = signal<TreasuryStudent[]>([]);
  cashStudent = signal<TreasuryStudent | null>(null);
  cash = { conceptType: 'Cooperadora' as PaymentConceptType, detail: '', amount: null as number | null, paidOn: new Date() as Date | null };
  cashError = signal<string | null>(null);
  readonly today = new Date();

  constructor(
    private readonly payments: PaymentReportsService,
    private readonly certificates: CertificatesService,
    private readonly treasury: TreasuryService
  ) {}

  ngOnInit(): void {
    this.search$.pipe(debounceTime(300), distinctUntilChanged()).subscribe(term => this.load(term));
    this.studentSearch$.pipe(
      debounceTime(300), distinctUntilChanged(),
      switchMap(term => term.trim().length < 2 ? of([]) : this.treasury.searchStudents(term.trim()).pipe(catchError(() => of([]))))
    ).subscribe(list => this.studentResults.set(list));
    this.load('');
  }

  onSearch(term: string): void { this.search$.next(term); }
  reload(): void { this.load(this.search); }

  private loadSub?: Subscription;
  private load(term: string): void {
    this.loadSub?.unsubscribe();
    this.loading.set(true);
    this.loadSub = this.payments.history(term).subscribe({
      next: list => { this.loading.set(false); this.error.set(null); this.items.set(list); },
      error: e => { this.loading.set(false); this.error.set(treasuryErrorMessage(e)); }
    });
  }

  key(item: PaymentHistoryItem): string { return `${item.source}-${item.id}`; }
  toggle(item: PaymentHistoryItem): void { this.expanded.set(this.expanded() === this.key(item) ? null : this.key(item)); }

  money(value: number | null): string {
    return value == null ? '—' : new Intl.NumberFormat('es-AR', { style: 'currency', currency: 'ARS' }).format(value);
  }

  viewReceipt(item: PaymentHistoryItem): void {
    const file$ = item.source === 'Report' ? this.payments.receipt(item.id) : this.certificates.getPaymentReceipt(item.id);
    file$.subscribe({
      next: openBlob,
      error: e => Swal.fire('Comprobante', treasuryErrorMessage(e), 'error')
    });
  }

  setVerified(item: PaymentHistoryItem, change: MatCheckboxChange): void {
    const verified = change.checked;
    this.saving.set(this.key(item));
    this.payments.setVerified(item, verified).subscribe({
      next: updated => {
        this.items.update(list => list.map(i => this.key(i) === this.key(updated) ? updated : i));
        this.saving.set(null);
      },
      error: e => {
        this.saving.set(null);
        // La casilla vuelve al estado que tenía.
        change.source.checked = !verified;
        Swal.fire('Verificación', treasuryErrorMessage(e), 'error');
      }
    });
  }

  // ── Cobro en efectivo ───────────────────────────────────────────
  openCash(): void {
    this.showCash.set(true);
    this.cashError.set(null);
  }

  closeCash(): void {
    this.showCash.set(false);
    this.cashStudent.set(null);
    this.studentSearch = '';
    this.studentResults.set([]);
    this.cash = { conceptType: 'Cooperadora', detail: '', amount: null, paidOn: new Date() };
  }

  onStudentSearch(term: string): void { this.studentSearch$.next(term); }
  pickStudent(student: TreasuryStudent): void { this.cashStudent.set(student); this.studentResults.set([]); }

  get cashValid(): boolean {
    const amount = Number(this.cash.amount);
    return !!this.cashStudent() && amount > 0 && !!this.cash.paidOn
      && (this.cash.conceptType !== 'Other' || !!this.cash.detail.trim());
  }

  saveCash(): void {
    const student = this.cashStudent();
    if (!student || !this.cashValid) return;
    this.saving.set('cash');
    this.cashError.set(null);
    this.payments.recordCash({
      studentId: student.id, conceptType: this.cash.conceptType, detail: this.cash.detail.trim() || null,
      amount: Number(this.cash.amount), paidOn: toIsoDate(this.cash.paidOn)!, channel: 'Cash'
    }).subscribe({
      next: item => {
        this.saving.set(null);
        this.items.update(list => [item, ...list]);
        this.closeCash();
        Swal.fire({ icon: 'success', title: 'Cobro registrado', text: `${item.studentName} ya lo ve en Mis pagos como verificado.`, timer: 2500, showConfirmButton: false });
      },
      error: e => { this.saving.set(null); this.cashError.set(treasuryErrorMessage(e)); }
    });
  }
}
