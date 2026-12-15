import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';

export interface CertificateIssuance {
  id: string;                 // publicId (Guid) del certificado emitido
  certificateNumber: string;
  certificateType: string;
  status: string;             // Ready cuando el PDF está disponible
  fileName: string;
  sha256?: string | null;
  createdAt: string;
  generatedAt?: string | null;
  downloadPath?: string | null; // /api/v1/certificates/issued/{publicId}/download
  lastError?: string | null;
}

export interface CertificateRequest {
  id: number;
  userId: number;
  username?: string;
  displayName?: string;
  email?: string;
  certificateType: string;
  status: 'Pending' | 'Approved' | 'Rejected';
  createdAt: string;
  updatedAt: string | null;
  kind?: string;
  studentCareerId?: number | null;
  examRegistrationId?: number | null;
  reviewedAt?: string | null;
  reviewedByUserId?: number | null;
  rejectionReason?: string | null;
  issuance?: CertificateIssuance | null;
  /** Comprobante del pago del arancel (opcional; hoy solo para alumno regular). */
  hasPaymentReceipt?: boolean;
  paymentReceiptFileName?: string | null;
  acceptsPaymentReceipt?: boolean;
}

export const CERTIFICATE_TYPES = [
  'Certificado de alumno regular',
  'Certificado de materias aprobadas',
  'Certificado de promedio',
  'Constancia de inscripción',
  'Constancia de egreso'
];

@Injectable({ providedIn: 'root' })
export class CertificatesService {
  private base = environment.apiServer;

  constructor(private readonly http: HttpClient) {}

  getMyCertificates(): Observable<{ success: boolean; requests: CertificateRequest[] }> {
    return this.http.get<{ success: boolean; requests: CertificateRequest[] }>(`${this.base}v1/certificates/my`);
  }

  requestCertificate(certificateType: string): Observable<{ success: boolean; request: CertificateRequest }> {
    return this.http.post<{ success: boolean; request: CertificateRequest }>(`${this.base}v1/certificates/request`, { certificateType });
  }

  /** Adjunta el comprobante del pago del arancel a una solicitud pendiente propia. */
  uploadPaymentReceipt(requestId: number, file: File): Observable<{ success: boolean; request: CertificateRequest }> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<{ success: boolean; request: CertificateRequest }>(`${this.base}v1/certificates/${requestId}/payment-receipt`, form);
  }

  /** Comprobante de pago (el alumno dueño o Administración). */
  getPaymentReceipt(requestId: number): Observable<Blob> {
    return this.http.get(`${this.base}v1/certificates/${requestId}/payment-receipt`, { responseType: 'blob' });
  }

  getAllCertificates(search?: string, status?: string | null): Observable<{ success: boolean; requests: CertificateRequest[] }> {
    let params = new HttpParams();
    if (search?.trim()) params = params.set('search', search.trim());
    if (status) params = params.set('status', status);
    return this.http.get<{ success: boolean; requests: CertificateRequest[] }>(`${this.base}v1/certificates/all`, { params });
  }

  approveCertificate(id: number): Observable<CertificateRequest> {
    return this.http.post<CertificateRequest>(`${this.base}v1/certificates/${id}/approve`, {});
  }

  rejectCertificate(id: number, reason: string): Observable<CertificateRequest> {
    return this.http.post<CertificateRequest>(`${this.base}v1/certificates/${id}/reject`, { reason });
  }

  /**
   * Descarga el PDF del certificado emitido (issued) como blob.
   * @param publicId Guid del certificado emitido (request.issuance.id).
   */
  downloadCertificate(publicId: string): Observable<Blob> {
    return this.http.get(`${this.base}v1/certificates/issued/${publicId}/download`, {
      responseType: 'blob'
    });
  }
}
