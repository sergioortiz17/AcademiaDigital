import { Component, OnInit, computed, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MatTabsModule } from '@angular/material/tabs';
import { Subject, debounceTime, distinctUntilChanged, forkJoin, switchMap, of, catchError } from 'rxjs';
import Swal from 'sweetalert2';
import { MaterialModule } from '../../../shared/material.module';
import { PaymentHistoryComponent } from './payment-history/payment-history.component';
import { PaymentAccountsComponent } from './payment-accounts/payment-accounts.component';
import { Career, CareerService } from '../../../core/services/career.service';
import { toIsoDate } from '../../../core/dates/ar-date-adapter';
import {
  BillingPlan, DEBT_STATUS_ES, DebtSummary, FinancialConcept, FinancialRate, PAYMENT_STATUS_ES, Payment, PaymentMethod,
  StudentDebt, TreasuryService, TreasuryStudent, TreasuryStudentCareer, saveBlob, treasuryErrorMessage
} from '../../../core/services/treasury.service';

interface PlanItemDraft { conceptId: number | null; installmentNumber: number; dueDate: Date | null; }

/**
 * Tesorería (Administración y Cooperadora): conceptos, aranceles, planes de cobro, cuotas por alumno,
 * registro de pagos y comprobantes. Los datos viven en el servicio de Finanzas.
 */
@Component({
  selector: 'app-treasury',
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule, MatTabsModule, PaymentHistoryComponent, PaymentAccountsComponent],
  templateUrl: './treasury.component.html',
  styleUrls: ['./treasury.component.scss']
})
export class TreasuryComponent implements OnInit {
  readonly debtStatus = DEBT_STATUS_ES;
  readonly paymentStatus = PAYMENT_STATUS_ES;
  readonly currentYear = new Date().getFullYear();

  // Catálogos
  careers = signal<Career[]>([]);
  concepts = signal<FinancialConcept[]>([]);
  rates = signal<FinancialRate[]>([]);
  plans = signal<BillingPlan[]>([]);
  methods = signal<PaymentMethod[]>([]);
  loadError = signal<string | null>(null);
  busy = signal(false);

  // Cuenta del alumno
  search = '';
  private readonly search$ = new Subject<string>();
  results = signal<TreasuryStudent[]>([]);
  student = signal<TreasuryStudent | null>(null);
  studentCareers = signal<TreasuryStudentCareer[]>([]);
  debts = signal<StudentDebt[]>([]);
  summary = signal<DebtSummary | null>(null);
  payments = signal<Payment[]>([]);
  /** Importe a pagar por cuota (publicId → importe). */
  toPay = signal<Record<string, number>>({});
  payTotal = computed(() => Object.values(this.toPay()).reduce((sum, v) => sum + (Number(v) || 0), 0));
  generate = { studentCareerId: null as number | null, billingPlanId: null as number | null };
  payment = { paymentMethodId: null as number | null, externalReference: '', notes: '' };

  // Formularios de configuración
  conceptForm = { code: '', name: '', description: '' };
  rateForm = { conceptId: null as number | null, careerId: null as number | null, academicYear: new Date().getFullYear(), amount: null as number | null, surchargePercentage: 0 };
  planForm = { name: '', careerId: null as number | null, academicYear: new Date().getFullYear(), items: [] as PlanItemDraft[] };

  constructor(private readonly treasury: TreasuryService, private readonly careerService: CareerService) {}

  ngOnInit(): void {
    this.loadCatalogs();
    this.planForm.items = [{ conceptId: null, installmentNumber: 1, dueDate: null }];
    this.search$.pipe(
      debounceTime(300), distinctUntilChanged(),
      switchMap(term => term.trim().length < 2 ? of([]) : this.treasury.searchStudents(term.trim()).pipe(catchError(() => of([]))))
    ).subscribe(list => this.results.set(list));
  }

  loadCatalogs(): void {
    this.loadError.set(null);
    forkJoin({
      careers: this.careerService.getCareers().pipe(catchError(() => of([] as Career[]))),
      concepts: this.treasury.getConcepts(),
      rates: this.treasury.getRates(),
      plans: this.treasury.getPlans(),
      methods: this.treasury.getPaymentMethods()
    }).subscribe({
      next: r => {
        this.careers.set(r.careers); this.concepts.set(r.concepts); this.rates.set(r.rates);
        this.plans.set(r.plans); this.methods.set(r.methods);
      },
      error: e => this.loadError.set(treasuryErrorMessage(e))
    });
  }

  careerName(id: number): string { return this.careers().find(c => c.id === id)?.name ?? `Carrera ${id}`; }
  conceptName(id: number): string { return this.concepts().find(c => c.id === id)?.name ?? `Concepto ${id}`; }
  activeConcepts(): FinancialConcept[] { return this.concepts().filter(c => c.isActive); }
  plansForStudent(): BillingPlan[] {
    const career = this.studentCareers().find(c => c.studentCareerId === this.generate.studentCareerId);
    return this.plans().filter(p => p.isActive && (!career || p.careerId === career.careerId));
  }

  // ── Cuenta del alumno ─────────────────────────────────────────────
  onSearch(term: string): void { this.search$.next(term); }

  selectStudent(s: TreasuryStudent): void {
    this.student.set(s);
    this.results.set([]);
    this.search = '';
    this.generate = { studentCareerId: null, billingPlanId: null };
    this.treasury.getStudentCareers(s.id).subscribe({
      next: careers => {
        const active = careers.filter(c => c.isActive);
        this.studentCareers.set(active);
        if (active.length === 1) this.generate.studentCareerId = active[0].studentCareerId;
      },
      error: () => this.studentCareers.set([])
    });
    this.reloadAccount();
  }

  clearStudent(): void {
    this.student.set(null);
    this.debts.set([]); this.payments.set([]); this.summary.set(null); this.toPay.set({});
  }

  reloadAccount(): void {
    const s = this.student();
    if (!s) return;
    forkJoin({
      debts: this.treasury.getStudentDebts(s.id),
      summary: this.treasury.getStudentSummary(s.id),
      payments: this.treasury.getStudentPayments(s.id)
    }).subscribe({
      next: r => {
        this.debts.set([...r.debts].sort((a, b) => a.dueDate.localeCompare(b.dueDate)));
        this.summary.set(r.summary);
        this.payments.set([...r.payments].sort((a, b) => b.createdAt.localeCompare(a.createdAt)));
        this.toPay.set({});
      },
      error: e => Swal.fire('Tesorería', treasuryErrorMessage(e), 'error')
    });
  }

  isPayable(d: StudentDebt): boolean { return d.status === 'Pending' || d.status === 'PartiallyPaid'; }
  isOverdue(d: StudentDebt): boolean { return this.isPayable(d) && d.dueDate.slice(0, 10) < toIsoDate(new Date())!; }

  toggleDebt(d: StudentDebt, checked: boolean): void {
    const next = { ...this.toPay() };
    if (checked) next[d.publicId] = d.outstandingAmount; else delete next[d.publicId];
    this.toPay.set(next);
  }

  setAmount(d: StudentDebt, value: number): void {
    this.toPay.set({ ...this.toPay(), [d.publicId]: value });
  }

  amountError(d: StudentDebt): string | null {
    const value = this.toPay()[d.publicId];
    if (value == null) return null;
    if (!(value > 0)) return 'Debe ser mayor a 0';
    if (value > d.outstandingAmount) return 'Supera el saldo';
    return null;
  }

  canPay(): boolean {
    const selected = this.debts().filter(d => this.toPay()[d.publicId] != null);
    return !!this.student() && !!this.payment.paymentMethodId && selected.length > 0
      && selected.every(d => !this.amountError(d)) && this.payTotal() > 0 && !this.busy();
  }

  async generateDebts(): Promise<void> {
    const s = this.student();
    const plan = this.plans().find(p => p.id === this.generate.billingPlanId);
    if (!s || !plan || !this.generate.studentCareerId) return;
    const ok = await Swal.fire({
      title: 'Generar cuotas',
      text: `Se van a generar ${plan.items.length} cuota(s) del plan «${plan.name}» para ${s.fullName}. ¿Confirma?`,
      icon: 'question', showCancelButton: true, confirmButtonText: 'Generar', cancelButtonText: 'Cancelar'
    });
    if (!ok.isConfirmed) return;
    this.busy.set(true);
    this.treasury.generateDebts({
      studentId: s.id, studentCareerId: this.generate.studentCareerId, billingPlanId: plan.id, academicYear: plan.academicYear
    }).subscribe({
      next: r => {
        this.busy.set(false);
        Swal.fire('Cuotas generadas', `Se generaron ${r.generatedDebtCount} cuota(s) por un total de ${this.money(r.totalAmount)}.`, 'success');
        this.reloadAccount();
      },
      error: e => { this.busy.set(false); Swal.fire('No se generaron las cuotas', treasuryErrorMessage(e), 'error'); }
    });
  }

  async registerPayment(): Promise<void> {
    const s = this.student();
    if (!s || !this.canPay()) return;
    if (!s.dni || s.dni.trim().length < 7) {
      Swal.fire('Falta el DNI', 'El alumno no tiene un DNI válido cargado en su ficha; corríjalo antes de registrar el pago.', 'warning');
      return;
    }
    const method = this.methods().find(m => m.id === this.payment.paymentMethodId)!;
    const total = Math.round(this.payTotal() * 100) / 100;
    const ok = await Swal.fire({
      title: 'Registrar pago',
      text: `${s.fullName} paga ${this.money(total)} (${method.name}). Se emitirá el comprobante. ¿Confirma?`,
      icon: 'question', showCancelButton: true, confirmButtonText: 'Registrar', cancelButtonText: 'Cancelar'
    });
    if (!ok.isConfirmed) return;
    this.busy.set(true);
    const allocations = Object.entries(this.toPay()).map(([debtPublicId, amount]) => ({ debtPublicId, amount: Math.round(Number(amount) * 100) / 100 }));
    this.treasury.registerPayment({
      studentId: s.id, studentName: s.fullName, studentDni: s.dni.trim(), paymentMethodId: method.id, amount: total,
      externalReference: this.payment.externalReference.trim() || null, notes: this.payment.notes.trim() || null, allocations
    }).pipe(switchMap(created => this.treasury.confirmPayment(created.publicId))).subscribe({
      next: confirmed => {
        this.busy.set(false);
        this.payment = { paymentMethodId: null, externalReference: '', notes: '' };
        const pending = confirmed.status === 'PendingReconciliation';
        Swal.fire(pending ? 'Pago registrado' : 'Pago confirmado',
          pending ? 'El pago queda a conciliar: el comprobante se emite cuando se concilie.' : 'El pago se registró y se emitió el comprobante.',
          'success');
        this.reloadAccount();
      },
      error: e => { this.busy.set(false); Swal.fire('No se registró el pago', treasuryErrorMessage(e), 'error'); this.reloadAccount(); }
    });
  }

  downloadReceipt(p: Payment): void {
    if (!p.receipt) return;
    this.treasury.downloadReceipt(p.receipt.publicId).subscribe({
      next: blob => saveBlob(blob, `comprobante-${p.receipt!.receiptNumber}.pdf`),
      error: e => Swal.fire('Comprobante', treasuryErrorMessage(e), 'error')
    });
  }

  // ── Configuración ─────────────────────────────────────────────────
  createConcept(): void {
    const f = this.conceptForm;
    if (f.code.trim().length < 2 || f.name.trim().length < 2) return;
    this.treasury.createConcept({ code: f.code.trim().toUpperCase(), name: f.name.trim(), description: f.description.trim() || null }).subscribe({
      next: c => { this.concepts.set([...this.concepts(), c]); this.conceptForm = { code: '', name: '', description: '' }; },
      error: e => Swal.fire('No se creó el concepto', treasuryErrorMessage(e), 'error')
    });
  }

  rateValid(): boolean {
    const f = this.rateForm;
    return !!f.conceptId && !!f.careerId && f.academicYear >= 2000 && f.academicYear <= 2200 && (f.amount ?? 0) > 0
      && f.surchargePercentage >= 0 && f.surchargePercentage <= 100;
  }

  createRate(): void {
    if (!this.rateValid()) return;
    const f = this.rateForm;
    this.treasury.createRate({ conceptId: f.conceptId!, careerId: f.careerId!, academicYear: f.academicYear, amount: f.amount!, surchargePercentage: f.surchargePercentage, studentCondition: null }).subscribe({
      next: r => { this.rates.set([...this.rates(), r]); this.rateForm = { ...this.rateForm, conceptId: null, amount: null, surchargePercentage: 0 }; },
      error: e => Swal.fire('No se guardó el arancel', treasuryErrorMessage(e), 'error')
    });
  }

  addPlanItem(): void {
    const items = this.planForm.items;
    this.planForm.items = [...items, { conceptId: items.at(-1)?.conceptId ?? null, installmentNumber: items.length + 1, dueDate: null }];
  }

  removePlanItem(i: number): void { this.planForm.items = this.planForm.items.filter((_, idx) => idx !== i); }

  planValid(): boolean {
    const f = this.planForm;
    return f.name.trim().length >= 2 && !!f.careerId && f.academicYear >= 2000 && f.academicYear <= 2200 && f.items.length > 0
      && f.items.every(i => !!i.conceptId && i.installmentNumber >= 1 && !!i.dueDate);
  }

  /** Conceptos del plan sin arancel cargado para esa carrera y año (la generación fallaría). */
  missingRates(): string[] {
    const f = this.planForm;
    if (!f.careerId) return [];
    const ids = [...new Set(f.items.map(i => i.conceptId).filter((x): x is number => !!x))];
    return ids.filter(id => !this.rates().some(r => r.isActive && r.conceptId === id && r.careerId === f.careerId && r.academicYear === f.academicYear))
      .map(id => this.conceptName(id));
  }

  createPlan(): void {
    if (!this.planValid()) return;
    const f = this.planForm;
    this.treasury.createPlan({
      name: f.name.trim(), careerId: f.careerId!, academicYear: f.academicYear,
      items: f.items.map(i => ({ conceptId: i.conceptId!, installmentNumber: i.installmentNumber, dueDate: toIsoDate(i.dueDate)! }))
    }).subscribe({
      next: p => {
        this.plans.set([...this.plans(), p]);
        this.planForm = { name: '', careerId: null, academicYear: this.currentYear, items: [{ conceptId: null, installmentNumber: 1, dueDate: null }] };
        Swal.fire('Plan creado', `El plan «${p.name}» quedó disponible para generar cuotas.`, 'success');
      },
      error: e => Swal.fire('No se creó el plan', treasuryErrorMessage(e), 'error')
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
