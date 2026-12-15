import { ChangeDetectorRef, Component, OnDestroy, OnInit, inject } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { Store } from '@ngrx/store';
import { forkJoin, of, Subject } from 'rxjs';
import { catchError, debounceTime, distinctUntilChanged, take, takeUntil } from 'rxjs/operators';
import Swal from 'sweetalert2';
import { CertificatesService, CertificateRequest, CERTIFICATE_TYPES } from '../../core/services/certificates.service';
import { PersonNameLookupService } from '../../core/services/person-name-lookup.service';
import { selectUserRole } from '../../store/account/account.selectors';
import { hasPermission } from '../../core/auth/permissions';
import { UserRole } from '../../store/account/account.actions';

@Component({
  selector: 'app-certificates',
  templateUrl: './certificates.component.html',
  styleUrls: ['./certificates.component.scss'],
  standalone: false
})
export class CertificatesComponent implements OnInit, OnDestroy {
  requests: CertificateRequest[] = [];
  allRequests: CertificateRequest[] = [];
  isLoading = false;
  isSubmitting = false;
  errorMsg = '';
  successMsg = '';
  showForm = false;
  selectedType = '';
  certificateTypes = CERTIFICATE_TYPES;
  UserRole = UserRole;
  userRole: UserRole | null = null;
  /** Admin o personal con permiso sobre el área (ManageCertificates): ve y gestiona como Administración. */
  get staffView(): boolean { return hasPermission(this.userRole, 'ManageCertificates'); }
  showMyRequests = false;

  // Admin filters
  searchTerm = '';
  selectedStatus: string | null = null;

  statusFilters = [
    { label: 'Todos',     value: null },
    { label: 'Pendientes', value: 'Pending' },
    { label: 'Aprobados',  value: 'Approved' },
    { label: 'Rechazados', value: 'Rejected' },
  ];

  displayedColumnsAlumno = ['certificateType', 'status', 'createdAt', 'actions'];
  displayedColumnsAdmin  = ['username', 'certificateType', 'status', 'createdAt', 'actions'];

  get displayedColumns() {
    return this.staffView
      ? this.displayedColumnsAdmin
      : this.displayedColumnsAlumno;
  }

  statusLabels: Record<string, string> = {
    Pending:  'Pendiente',
    Approved: 'Aprobado',
    Rejected: 'Rechazado'
  };

  private readonly destroy$ = new Subject<void>();
  private readonly search$  = new Subject<string>();

  sortColumn: 'username' | 'certificateType' | 'status' | 'createdAt' = 'createdAt';
  sortDirection: 'asc' | 'desc' = 'desc';

  processingIds = new Set<number>();
  downloadingIds = new Set<number>();

  // ── Certificado de alumno regular: arancel y comprobante de pago (opcional) ──
  static readonly REGULAR_STUDENT = 'Certificado de alumno regular';
  private static readonly RECEIPT_TYPES = ['application/pdf', 'image/png', 'image/jpeg'];
  private static readonly RECEIPT_MAX_BYTES = 5 * 1024 * 1024;
  private readonly sanitizer = inject(DomSanitizer);
  /** Panel abierto al elegir el certificado de alumno regular. */
  paymentPanelOpen = false;
  receiptFile: File | null = null;
  receiptPreview: { url: string; safeUrl: SafeResourceUrl; isPdf: boolean; sizeLabel: string } | null = null;
  receiptError = '';
  attachingIds = new Set<number>();
  viewingReceiptIds = new Set<number>();

  onReceiptSelected(input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.receiptError = this.validateReceipt(file);
    if (this.receiptError) return;
    this.clearReceipt();
    this.receiptFile = file;
    const url = URL.createObjectURL(file);
    this.receiptPreview = {
      url,
      safeUrl: this.sanitizer.bypassSecurityTrustResourceUrl(url),
      isPdf: file.type === 'application/pdf',
      sizeLabel: file.size < 1024 * 1024 ? `${Math.max(1, Math.round(file.size / 1024))} KB` : `${(file.size / 1024 / 1024).toFixed(1)} MB`
    };
  }

  clearReceipt(): void {
    if (this.receiptPreview) URL.revokeObjectURL(this.receiptPreview.url);
    this.receiptPreview = null;
    this.receiptFile = null;
  }

  cancelPaymentPanel(): void {
    this.clearReceipt();
    this.receiptError = '';
    this.paymentPanelOpen = false;
  }

  /** Crea la solicitud y, si eligió un comprobante, lo adjunta. */
  sendToAdministration(): void {
    if (this.isSubmitting) return;
    const file = this.receiptFile;
    this.isSubmitting = true;
    this.errorMsg = '';
    this.certificatesService.requestCertificate(CertificatesComponent.REGULAR_STUDENT).subscribe({
      next: res => {
        const created = res.request;
        this.allRequests.unshift(created);
        if (!file) {
          this.finishSend('Solicitud enviada a Administración.');
          return;
        }
        this.certificatesService.uploadPaymentReceipt(created.id, file).subscribe({
          next: uploaded => {
            this.replaceRequest(uploaded.request);
            this.finishSend('Solicitud y comprobante de pago enviados a Administración.');
          },
          error: () => {
            this.finishSend('');
            this.errorMsg = 'La solicitud se envió, pero no se pudo adjuntar el comprobante. Puede adjuntarlo desde «Ver mis solicitudes».';
            this.cdr.detectChanges();
          }
        });
      },
      error: err => {
        this.errorMsg = err.message || 'Error al enviar la solicitud.';
        this.isSubmitting = false;
        this.cdr.detectChanges();
      }
    });
  }

  /** Desde «Mis solicitudes»: adjuntar el comprobante a una solicitud pendiente que no lo tiene. */
  attachReceipt(request: CertificateRequest, input: HTMLInputElement): void {
    const file = input.files?.[0];
    input.value = '';
    if (!file || this.attachingIds.has(request.id)) return;
    const invalid = this.validateReceipt(file);
    if (invalid) { this.errorMsg = invalid; this.cdr.detectChanges(); return; }
    this.attachingIds.add(request.id);
    this.certificatesService.uploadPaymentReceipt(request.id, file).subscribe({
      next: res => {
        this.attachingIds.delete(request.id);
        this.replaceRequest(res.request);
        this.successMsg = 'Comprobante de pago enviado a Administración.';
        this.cdr.detectChanges();
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
      },
      error: err => {
        this.attachingIds.delete(request.id);
        this.errorMsg = err?.error?.msg || err.message || 'No se pudo adjuntar el comprobante.';
        this.cdr.detectChanges();
      }
    });
  }

  canAttachReceipt(request: CertificateRequest): boolean {
    return request.status === 'Pending' && !!request.acceptsPaymentReceipt && !request.hasPaymentReceipt;
  }

  /** Abre el comprobante en otra pestaña (alumno dueño o Administración). */
  viewReceipt(request: CertificateRequest): void {
    if (!request.hasPaymentReceipt || this.viewingReceiptIds.has(request.id)) return;
    this.viewingReceiptIds.add(request.id);
    // La pestaña se abre antes de la descarga para que el navegador no la bloquee.
    const tab = window.open('', '_blank');
    this.certificatesService.getPaymentReceipt(request.id).subscribe({
      next: blob => {
        this.viewingReceiptIds.delete(request.id);
        const url = URL.createObjectURL(blob);
        if (tab) tab.location.href = url; else window.open(url, '_blank');
        setTimeout(() => URL.revokeObjectURL(url), 60_000);
        this.cdr.detectChanges();
      },
      error: () => {
        this.viewingReceiptIds.delete(request.id);
        tab?.close();
        this.errorMsg = 'No se pudo abrir el comprobante de pago.';
        this.cdr.detectChanges();
      }
    });
  }

  private validateReceipt(file: File): string {
    if (!CertificatesComponent.RECEIPT_TYPES.includes(file.type)) return 'El comprobante debe ser PDF, JPG o PNG.';
    if (file.size > CertificatesComponent.RECEIPT_MAX_BYTES) return 'El comprobante debe pesar hasta 5 MB.';
    return '';
  }

  private finishSend(message: string): void {
    this.isSubmitting = false;
    this.cancelPaymentPanel();
    this.applyFilters();
    if (message) {
      this.successMsg = message;
      setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
    }
    this.cdr.detectChanges();
  }

  /** Indica si la fila tiene un certificado emitido y listo para descargar. */
  canDownload(request: CertificateRequest): boolean {
    return request.status === 'Approved'
      && !!request.issuance
      && request.issuance.status === 'Ready'
      && !!request.issuance.id;
  }

  downloadCertificate(request: CertificateRequest): void {
    if (!this.canDownload(request) || !request.issuance) return;
    if (this.downloadingIds.has(request.id)) return;

    const issuance = request.issuance;
    this.downloadingIds.add(request.id);
    this.errorMsg = '';
    this.cdr.detectChanges();

    this.certificatesService.downloadCertificate(issuance.id).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const anchor = document.createElement('a');
        anchor.href = url;
        anchor.download = issuance.fileName || `${issuance.certificateNumber || 'certificado'}.pdf`;
        document.body.appendChild(anchor);
        anchor.click();
        document.body.removeChild(anchor);
        URL.revokeObjectURL(url);
        this.downloadingIds.delete(request.id);
        this.cdr.detectChanges();
      },
      error: () => {
        this.downloadingIds.delete(request.id);
        this.errorMsg = 'No se pudo descargar el certificado. Intente nuevamente.';
        this.cdr.detectChanges();
      }
    });
  }

  constructor(
    private readonly certificatesService: CertificatesService,
    private readonly store: Store,
    private readonly cdr: ChangeDetectorRef,
    private readonly personNames: PersonNameLookupService
  ) {}

  ngOnInit(): void {
    this.store.select(selectUserRole).pipe(take(1)).subscribe(role => {
      this.userRole = role as UserRole;
      if (this.staffView) {
        this.loadRequests();
      }
    });

    this.search$.pipe(
      debounceTime(350),
      distinctUntilChanged(),
      takeUntil(this.destroy$)
    ).subscribe(() => this.loadRequests());
  }

  ngOnDestroy(): void {
    this.clearReceipt();
    this.destroy$.next();
    this.destroy$.complete();
  }

  onSearchChange(value: string): void {
    this.searchTerm = value;
    this.search$.next(value);
  }

  onStatusFilter(status: string | null): void {
    this.selectedStatus = status;
    if (this.staffView) {
        this.loadRequests();
    }
    else {
        this.applyFilters();
    }
  }

  loadRequests(): void {
    if (this.isLoading) return;
    this.isLoading = true;
    this.errorMsg = '';

    const obs = this.staffView
      ? this.certificatesService.getAllCertificates(this.searchTerm, this.selectedStatus)
      : this.certificatesService.getMyCertificates();

    const names$ = this.staffView
      ? this.personNames.getNamesByUserId().pipe(catchError(() => of(null)))
      : of(null);

    forkJoin({ response: obs, names: names$ }).pipe(takeUntil(this.destroy$)).subscribe({
      next: ({ response, names }) => {
         this.allRequests = response.requests.map(request => ({
           ...request,
           displayName: names?.get(request.userId) || request.username || ''
         }));
         this.applyFilters();
         if (this.staffView && !names) {
           this.errorMsg = 'No se pudieron consultar todos los nombres completos; se muestran los nombres de usuario disponibles.';
         }
         this.isLoading = false;
         this.cdr.detectChanges();
      },
      error: () => {
        this.errorMsg = 'Error al cargar certificados.';
        this.isLoading = false;
        this.cdr.detectChanges();
      }
    });
  }

  submitRequest(): void {
    if (!this.selectedType || this.isSubmitting) return;
    this.isSubmitting = true;
    this.errorMsg = '';
    this.certificatesService.requestCertificate(this.selectedType).subscribe({
      next: (res) => {
        this.allRequests.unshift(res.request);
        this.applyFilters();
        this.successMsg = 'Solicitud enviada correctamente.';
        //this.showForm = false;
        this.selectedType = '';
        this.isSubmitting = false;
        this.cdr.detectChanges();
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
      },
      error: (err) => {
        this.errorMsg = err.message || 'Error al enviar la solicitud.';
        this.isSubmitting = false;
        this.cdr.detectChanges();
      }
    });
  }

  sortBy(column: 'username' | 'certificateType' | 'status' | 'createdAt'): void {

  if (this.sortColumn === column) {

    this.sortDirection =
      this.sortDirection === 'asc'
      ? 'desc'
      : 'asc';

  } else {
    this.sortColumn = column;
    this.sortDirection = 'asc';
  }

  this.requests.sort((a, b) => {

    let valueA: any;
    let valueB: any;

    switch (column) {

      case 'username':
        valueA = (a.displayName || a.username)?.toLowerCase();
        valueB = (b.displayName || b.username)?.toLowerCase();
        break;

      case 'certificateType':
        valueA = a.certificateType?.toLowerCase();
        valueB = b.certificateType?.toLowerCase();
        break;

      case 'status':
        valueA = a.status?.toLowerCase();
        valueB = b.status?.toLowerCase();
        break;

      case 'createdAt':
        valueA = new Date(a.createdAt).getTime();
        valueB = new Date(b.createdAt).getTime();
        break;

    }

    if (valueA < valueB)
      return this.sortDirection === 'asc' ? -1 : 1;

    if (valueA > valueB)
      return this.sortDirection === 'asc' ? 1 : -1;

    return 0;

  });

  this.requests = [...this.requests];

this.cdr.detectChanges();
}

openMyRequests(): void {
    this.showMyRequests = true;
    this.selectedStatus = null;
    this.searchTerm = '';
    this.loadRequests();
}

closeMyRequests(): void {
    this.showMyRequests = false;
    this.selectedStatus = null;
    this.requests = [];
    this.allRequests = [];
}

async approveRequest(request: CertificateRequest): Promise<void> {
    if (this.processingIds.has(request.id)) return;
    const confirmation = await Swal.fire({
      icon: 'warning',
      titleText: 'Aprobar solicitud',
      text: `¿Aprobar la solicitud de ${request.certificateType} de ${this.applicantName(request)}?`,
      showCancelButton: true,
      confirmButtonText: 'Aprobar',
      cancelButtonText: 'Cancelar',
      confirmButtonColor: '#198754',
      reverseButtons: true,
      focusCancel: true
    });
    if (!confirmation.isConfirmed) return;

    this.processingIds.add(request.id);
    this.certificatesService.approveCertificate(request.id).subscribe({
      next: (updated) => {
        this.replaceRequest(updated);
        this.processingIds.delete(request.id);
        this.successMsg = 'Solicitud aprobada correctamente.';
        this.cdr.detectChanges();
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
      },
      error: (err) => {
        this.processingIds.delete(request.id);
        this.errorMsg = err.message || 'Error al aprobar la solicitud.';
        this.cdr.detectChanges();
      }
    });
}

async rejectRequest(request: CertificateRequest): Promise<void> {
    if (this.processingIds.has(request.id)) return;

    const result = await Swal.fire<string>({
      icon: 'warning',
      titleText: 'Rechazar solicitud',
      text: `Ingrese el motivo para rechazar la solicitud de ${request.certificateType} de ${this.applicantName(request)} (al menos 3 caracteres).`,
      input: 'textarea',
      inputPlaceholder: 'Explique brevemente por qué se rechaza la solicitud',
      inputAttributes: {
        'aria-label': 'Motivo del rechazo',
        maxlength: '1000',
        rows: '3'
      },
      showCancelButton: true,
      confirmButtonText: 'Rechazar',
      cancelButtonText: 'Cancelar',
      confirmButtonColor: '#dc3545',
      reverseButtons: true,
      focusCancel: true,
      // "Rechazar" queda deshabilitado hasta escribir un motivo de al menos 3 caracteres.
      didOpen: () => {
        const confirm = Swal.getConfirmButton();
        const input = Swal.getInput();
        if (!confirm || !input) return;
        confirm.disabled = true;
        input.addEventListener('input', () => { confirm.disabled = input.value.trim().length < 3; });
      },
      preConfirm: (value) => {
        const reason = value.trim();
        if (reason.length < 3) {
          Swal.showValidationMessage('El motivo debe tener al menos 3 caracteres.');
          return false;
        }
        return reason;
      }
    });
    if (!result.isConfirmed || !result.value) return;

    this.processingIds.add(request.id);
    this.certificatesService.rejectCertificate(request.id, result.value).subscribe({
      next: (updated) => {
        this.replaceRequest(updated);
        this.processingIds.delete(request.id);
        this.successMsg = 'Solicitud rechazada correctamente.';
        this.cdr.detectChanges();
        setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
      },
      error: (err) => {
        this.processingIds.delete(request.id);
        this.errorMsg = err.message || 'Error al rechazar la solicitud.';
        this.cdr.detectChanges();
      }
    });
}

private replaceRequest(updated: CertificateRequest): void {
    this.allRequests = this.allRequests.map(r => r.id === updated.id
      ? { ...updated, displayName: updated.displayName || r.displayName || updated.username || '' }
      : r);
    this.applyFilters();
}

applicantName(request: CertificateRequest): string {
    return request.displayName || request.username || 'Solicitante sin nombre';
}

private applyFilters(): void {

    this.requests = [...this.allRequests];

    if (this.selectedStatus) {

        this.requests = this.requests.filter(
            x => x.status === this.selectedStatus
        );
    }
}

selectCertificate(type: string): void {
  if (this.isSubmitting) {
    return;
  }
  // Alumno regular: primero el arancel y el comprobante (opcional), después se envía a Administración.
  if (type === CertificatesComponent.REGULAR_STUDENT) {
    this.paymentPanelOpen = true;
    this.receiptError = '';
    return;
  }
  this.selectedType = type;
  this.submitRequest();
}

}
