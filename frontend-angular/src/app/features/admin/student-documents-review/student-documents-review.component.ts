import { ChangeDetectorRef, Component, OnInit } from '@angular/core';
import Swal from 'sweetalert2';
import { MatDialog } from '@angular/material/dialog';
import { StudentRecordDialogComponent } from '../student-record-dialog/student-record-dialog.component';
import {
  AdmissionDocumentsService,
  StudentDocumentReviewItem,
  StudentDocumentStatus,
  documentStatusLabel,
  saveBlob, StudentDocumentStatusChange } from '../../../core/services/admission-documents.service';

/** Bandeja de Administración para revisar los requisitos de ingreso que suben los alumnos. */
@Component({
  selector: 'app-student-documents-review',
  templateUrl: './student-documents-review.component.html',
  styleUrls: ['./student-documents-review.component.scss'],
  standalone: false
})
export class StudentDocumentsReviewComponent implements OnInit {
  items: StudentDocumentReviewItem[] = [];
  status: StudentDocumentStatus | null = 'Submitted';
  searchTerm = '';
  isLoading = false;
  processingId: number | null = null;
  errorMsg = '';
  readonly statusLabel = documentStatusLabel;
  /** Documento con el historial desplegado y los historiales ya cargados. */
  openHistoryId: number | null = null;
  history: Record<number, StudentDocumentStatusChange[]> = {};
  readonly statuses: { value: StudentDocumentStatus | null; label: string }[] = [
    { value: 'Submitted', label: 'En revisión' },
    { value: 'Approved', label: 'Aprobados' },
    { value: 'Rejected', label: 'Rechazados' },
    { value: null, label: 'Todos' }
  ];

  constructor(
    private readonly dialog: MatDialog,
    private readonly service: AdmissionDocumentsService,
    private readonly cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.isLoading = true;
    this.errorMsg = '';
    this.service.getForReview(this.status).subscribe({
      next: items => {
        this.items = items;
        this.isLoading = false;
        this.cdr.markForCheck();
      },
      error: err => {
        this.errorMsg = err?.message || 'No se pudieron cargar los documentos.';
        this.isLoading = false;
        this.cdr.markForCheck();
      }
    });
  }

  get filteredItems(): StudentDocumentReviewItem[] {
    const term = this.searchTerm.trim().toLowerCase();
    if (!term) return this.items;
    return this.items.filter(item =>
      item.studentName.toLowerCase().includes(term)
      || (item.legajoNumber ?? '').toLowerCase().includes(term)
      || (item.dni ?? '').includes(term));
  }

  download(item: StudentDocumentReviewItem): void {
    this.service.download(item.document.studentId, item.document.id).subscribe({
      next: blob => saveBlob(blob, item.document.originalFileName),
      error: err => {
        this.errorMsg = err?.message || 'No se pudo descargar el archivo.';
        this.cdr.markForCheck();
      }
    });
  }

  approve(item: StudentDocumentReviewItem): void {
    this.review(item, 'Approved', null);
  }

  async reject(item: StudentDocumentReviewItem): Promise<void> {
    const result = await Swal.fire({
      titleText: 'Rechazar documento',
      text: `Indique a ${item.studentName} qué tiene que corregir.`,
      input: 'textarea',
      inputPlaceholder: 'Ej: el analítico no se lee, vuelva a escanearlo.',
      showCancelButton: true,
      confirmButtonText: 'Rechazar',
      cancelButtonText: 'Cancelar',
      inputValidator: value => (value?.trim().length ?? 0) < 3 ? 'Escriba el motivo (al menos 3 caracteres).' : null
    });
    if (result.isConfirmed) this.review(item, 'Rejected', String(result.value).trim());
  }

  /** Corrige una decisión ya tomada: nuevo estado y motivo obligatorio; queda en el historial. */
  async changeStatus(item: StudentDocumentReviewItem): Promise<void> {
    const options: Record<string, string> = {};
    for (const s of ['Submitted', 'Approved', 'Rejected'] as const)
      if (s !== item.document.status) options[s] = documentStatusLabel(s);
    const result = await Swal.fire({
      titleText: 'Cambiar estado',
      html: `${item.document.requirementName} de <b>${item.studentName}</b>: hoy está <b>${documentStatusLabel(item.document.status)}</b>.`,
      input: 'select',
      inputOptions: options,
      inputPlaceholder: 'Nuevo estado',
      showCancelButton: true,
      confirmButtonText: 'Siguiente',
      cancelButtonText: 'Cancelar',
      inputValidator: value => value ? null : 'Elija el nuevo estado.'
    });
    if (!result.isConfirmed) return;
    const status = result.value as 'Submitted' | 'Approved' | 'Rejected';
    const reason = await Swal.fire({
      titleText: 'Motivo del cambio',
      input: 'textarea',
      inputPlaceholder: 'Ej: se revisó de nuevo el analítico y está completo.',
      showCancelButton: true,
      confirmButtonText: 'Guardar cambio',
      cancelButtonText: 'Cancelar',
      inputValidator: value => (value?.trim().length ?? 0) < 3 ? 'Escriba el motivo (al menos 3 caracteres).' : null
    });
    if (reason.isConfirmed) this.review(item, status, String(reason.value).trim());
  }

  toggleHistory(item: StudentDocumentReviewItem): void {
    const id = item.document.id;
    this.openHistoryId = this.openHistoryId === id ? null : id;
    if (this.openHistoryId === id) {
      delete this.history[id];
      this.service.history(item.document.studentId, id).subscribe({
        next: changes => { this.history[id] = changes; this.cdr.markForCheck(); },
        error: () => { this.history[id] = []; this.cdr.markForCheck(); }
      });
    }
  }

  openStudent(item: StudentDocumentReviewItem): void {
    this.dialog.open(StudentRecordDialogComponent, {
      width: '760px', maxWidth: '95vw',
      data: { studentId: item.document.studentId, studentName: item.studentName }
    });
  }

  private review(item: StudentDocumentReviewItem, status: 'Submitted' | 'Approved' | 'Rejected', observation: string | null): void {
    this.processingId = item.document.id;
    this.service.review(item.document.studentId, item.document.id, status, observation).subscribe({
      next: () => {
        this.processingId = null;
        this.load();
      },
      error: err => {
        this.processingId = null;
        this.errorMsg = err?.message || 'No se pudo guardar la revisión.';
        this.cdr.markForCheck();
      }
    });
  }
}
