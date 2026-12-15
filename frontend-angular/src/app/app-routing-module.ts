import { NgModule } from '@angular/core';
import { RouterModule, Routes } from '@angular/router';
import { AdminLayoutComponent } from './layouts/admin-layout/admin-layout.component';
import { AuthGuard } from './core/guards/auth.guard';
import { RoleGuard } from './core/guards/role.guard';
import { UserRole } from './store/account/account.actions';
import { platformEntryFor } from './core/routing/platform-hosts';

const routes: Routes = [
  {
    path: 'auth',
    loadChildren: () => import('./features/auth/auth.module').then(m => m.AuthModule)
  },
  {
    path: 'app',
    component: AdminLayoutComponent,
    canActivate: [AuthGuard],
    children: [
      {
        path: 'dashboard',
        loadChildren: () => import('./features/dashboard/dashboard.module').then(m => m.DashboardModule)
      },
      {
        path: 'courses',
        loadChildren: () => import('./features/courses/courses.module').then(m => m.CoursesModule)
      },
      {
        // Inscripción a materias y mesas: solo alumnos. El Admin, el profesor y los demás roles
        // no se inscriben (el alta de inscripción también responde 403 para ellos).
        path: 'enrollments',
        canActivate: [RoleGuard],
        data: { roles: [UserRole.Alumno] },
        loadChildren: () => import('./features/enrollments/enrollments.module').then(m => m.EnrollmentsModule)
      },
      {
        path: 'calendar',
        loadChildren: () => import('./features/calendar/calendar.module').then(m => m.CalendarModule)
      },
      {
        path: 'teachers',
        loadChildren: () => import('./features/teachers/teachers.module').then(m => m.TeachersModule)
      },
      {
        path: 'certificates',
        loadChildren: () => import('./features/certificates/certificates.module').then(m => m.CertificatesModule)
      },
      {
        path: 'grades',
        loadChildren: () => import('./features/grades/grades.module').then(m => m.GradesModule)
      },
      {
        path: 'academic-history',
        loadChildren: () => import('./features/academic-history/academic-history.module').then(m => m.AcademicHistoryModule)
      },
      {
        path: 'attendance',
        loadChildren: () => import('./features/attendance/attendance.module').then(m => m.AttendanceModule)
      },
      {
        path: 'messages',
        loadChildren: () => import('./features/messages/messages.module').then(m => m.MessagesModule)
      },
      {
        path: 'profile',
        loadChildren: () => import('./features/profile/profile.module').then(m => m.ProfileModule)
      },
      {
        path: 'admission-documents',
        loadChildren: () => import('./features/admission-documents/admission-documents.module').then(m => m.AdmissionDocumentsModule)
      },
      {
        // Alumnos del docente (antes usaba la ruta de administración).
        path: 'students',
        canActivate: [RoleGuard],
        data: { roles: [UserRole.Profesor], permission: 'ManageGrades' },
        loadComponent: () => import('./features/admin/students-condition/students-condition.component').then(m => m.StudentsConditionComponent)
      },
      {
        path: 'my-payments',
        canActivate: [RoleGuard],
        data: { roles: [UserRole.Alumno] },
        loadComponent: () => import('./features/my-payments/my-payments.component').then(m => m.MyPaymentsComponent)
      },
      {
        path: 'admin',
        loadChildren: () => import('./features/admin/admin.module').then(m => m.AdminModule)
      },
      { path: '', redirectTo: 'dashboard/default', pathMatch: 'full' }
    ]
  },
  {
    // Alta de instituciones: fuera de AuthGuard, se protege con la clave de operador (no es un usuario).
    path: 'platform',
    loadChildren: () => import('./features/platform/platform.module').then(m => m.PlatformModule)
  },
  {
    // Landing comercial (academiadigital.<dominio>). En local se abre con /landing.
    path: 'landing',
    loadComponent: () => import('./features/landing/landing.component').then(m => m.LandingComponent)
  },
  // La raíz depende del dominio: landing, panel del operador o login de la institución.
  { path: '', redirectTo: () => platformEntryFor(location.hostname) ?? 'auth/signin', pathMatch: 'full' },
  { path: '**', redirectTo: 'auth/signin' }
];

@NgModule({
  imports: [RouterModule.forRoot(routes)],
  exports: [RouterModule]
})
export class AppRoutingModule { }
