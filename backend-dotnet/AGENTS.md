# AGENTS.md — Backend AcademiaDigital

Este archivo es la memoria operativa del backend. Aplica a todo lo que está dentro de `backend-dotnet/` y debe consultarse antes de modificar código. La implementación y las migraciones son la fuente de verdad; los README y documentos de análisis pueden quedar desactualizados.

## Estado actual

Actualizado: **2026-12-15**.

- Solución ASP.NET Core **.NET 8 / C# 12**, con Entity Framework Core 8 y SQL Server.
- Arquitectura en cuatro proyectos: `Domain`, `Application`, `Infrastructure` y `API`.
- Rama observada al actualizar este documento: `modulo_5_backend`.
- Último commit que afectó `backend-dotnet/`: `87f13cb` (`test(api): add Playwright regression suite and Allure CI`, 2026-08-01).
- Última migración: `20261215124800_AddStudentPaymentReportsAndAccounts` (control: `RenameDefaultInstitutionToTecnico`).
- Verificación local hecha el 2026-08-24: build Release pasa con **0 warnings y 0 errores**; Unit Tests pasan **291/291** —194 Domain y 97 Application—, ArchUnitNET **8/8**, modelo EF sin cambios pendientes y `npm.cmd run typecheck` pasa.
- La solución incluye unit tests de Domain y Application, además de `tests/AcademiaDigital.ArchitectureTests/`. Las pruebas funcionales automatizadas siguen en `tests/api-regression/` (Playwright + TypeScript + Zod + Allure).
- Regresión E2E vigente: typecheck, migración/backfill M1–M11, M4 **7/7**, M5 **3/3**, M6–M11 **1/1** cada uno y **34/34 tests pasaron** sobre SQL Server Docker el 2026-08-24; Swagger confirmó 196 operaciones y Allure fue generado. Evidencia en `tests/api-regression/analysis/m11-receipts-2026-08-24.md`.

## Arquitectura objetivo y dependencias

El backend es un monolito modular con **Clean Architecture**, casos de uso explícitos estilo Command/Query Handler, repositorios específicos y Unit of Work. Esta sección es normativa: el código heredado que no la cumpla se considera una excepción, no un patrón para copiar.

```text
HTTP
  -> API Controller
  -> Application Command/Query Handler
  -> Domain rules + repository/service ports
  -> Infrastructure implementation
  -> SQL Server or external adapter
```

Dirección de dependencias permitida:

- `Domain`: no referencia otros proyectos de la solución.
- `Application` → `Domain`.
- `Infrastructure` → `Application` + `Domain`.
- `API` → `Application` + `Infrastructure`.

La referencia `API` → `Infrastructure` existe para el composition root y el arranque. No autoriza a controllers a consumir `AppDbContext`, repositorios concretos o servicios concretos de Infrastructure.

### Responsabilidad de cada capa

| Capa | Debe contener | No debe contener |
|---|---|---|
| Domain | Entidades, enums, excepciones de negocio, invariantes, servicios puros e interfaces de repositorios existentes. | EF Core, SQL, HTTP, DTOs de transporte, configuración, logging, filesystem o SDKs externos. |
| Application | Commands, queries, handlers, DTOs, facades, autorización contextual y puertos como Unit of Work, archivos, email o PDF. | `DbContext`, LINQ de EF, SQL, `HttpContext`, `IActionResult`, controllers o implementaciones de proveedores. |
| Infrastructure | `AppDbContext`, configuraciones EF, migraciones, repositorios y adaptadores concretos de JWT, archivos, email o PDF. | Decisiones de flujo HTTP, permisos de endpoint u orquestación extensa de casos de uso. |
| API | Controllers delgados, modelos exclusivamente HTTP, middleware, Swagger y composición de dependencias. | Reglas de negocio, consultas EF, transacciones, acceso directo a archivos o construcción manual de repositorios. |

Reglas de ubicación:

- Los repositorios de entidades mantienen sus contratos en `Domain/Interfaces/Repositories` por consistencia con la solución actual. No duplicar la misma abstracción en Application.
- Los puertos de infraestructura requeridos por un caso de uso nuevo —por ejemplo `IFileStorage`, `IEmailSender` o `IPdfGenerator`— van en `Application/Interfaces` y su implementación en Infrastructure.
- Los DTOs que cruzan controller y handler van en Application. Un modelo puede quedar en API sólo si representa una preocupación puramente HTTP, como binding multipart o headers.
- Las entidades Domain nunca se devuelven directamente desde un controller. Application debe proyectarlas a DTOs.
- Las reglas deterministas y reutilizables pertenecen a Domain Services; las reglas que necesitan repositorios se orquestan en Application.

## Patrón canónico para una funcionalidad

Cada operación nueva debe formar una vertical slice dentro de las cuatro capas existentes:

1. Definir o ajustar entidad, enum e invariantes en Domain.
2. Definir el puerto de persistencia o servicio sólo si no existe uno adecuado.
3. Crear un `Command` o `Query` y un handler en `Application/UseCases/<Modulo>`.
4. Hacer que el handler valide relaciones, aplique reglas, coordine repositorios y devuelva un DTO.
5. Implementar persistencia/adaptadores en Infrastructure y su configuración EF cuando corresponda.
6. Exponer el caso de uso desde un controller delgado y registrar sus dependencias en DI.
7. Agregar migración, pruebas de regla y regresión de API en la misma entrega.

Convenciones del patrón:

- Mantener Commands y Queries separados conceptualmente, aunque no se use una librería CQRS.
- Continuar con handlers registrados explícitamente. No introducir MediatR, un bus interno, generic repositories ni otro framework transversal en un único módulo sin una decisión arquitectónica para toda la solución.
- Un handler representa un caso de uso. No crear servicios genéricos con CRUD de módulos distintos ni agregar responsabilidades nuevas a `StudentManagementService`.
- Los módulos se comunican mediante contratos de Application o reglas/entidades compartidas de Domain; nunca invocando controllers ni repositorios concretos de otro módulo.
- Usar `TimeProvider` inyectado en código nuevo dependiente del tiempo —expiraciones, reservas, asistencia, pagos— en lugar de dispersar `DateTime.UtcNow`, para permitir pruebas deterministas.

## Persistencia, atomicidad y concurrencia

- El handler de Application es dueño del límite transaccional de un caso de uso multi-entidad.
- Para una única escritura simple puede conservarse el patrón actual del repositorio. Para dos o más escrituras relacionadas, usar `IUnitOfWork.ExecuteInTransactionAsync`; no abrir transacciones en controllers.
- No crear transacciones anidadas ni mezclar una transacción manual con llamadas que usen otro `DbContext`.
- Toda operación reintentable o expuesta a doble envío debe tener idempotencia respaldada por un índice único, no sólo por una consulta previa.
- Toda unicidad o invariante que pueda romperse por concurrencia debe validarse en Application y reforzarse en SQL Server con índices, constraints o `rowversion`.
- En M4, una `Commission` representa un único pool de admisión: puede tener como máximo un `AdmissionForm`, el formulario dirigido exige capacidad explícita y el lock serializable por formulario protege ese pool. `CommissionId = null` se reserva para formularios generales/legacy. No permitir varios formularios para una comisión sin introducir primero un agregado de capacidad compartida y migrar esta invariante.
- En M4, la rematriculación es append-only y única por `StudentCareer + AcademicYear`; sólo avanza al año calendario inmediato siguiente y reemplaza la asignación académica vigente dentro de la misma transacción serializable. No implementar rematriculaciones como sobrescritura de `StudentCareer` ni agregarlas a `StudentManagementService`.
- En M4, `Confirmed` exige una versión `Approved` de cada `DocumentRequirement` obligatorio, activo, vigente y aplicable globalmente o a la carrera. Los documentos de postulación son versiones del requisito: al presentar una nueva se expira la versión `Submitted`/`Approved` anterior; no reutilizar `StudentDocument` antes de que exista un `Student` ni mover este flujo a `StudentManagementService`.
- En M4, la transición a `Confirmed` crea atómicamente exactamente un snapshot inmutable del acuerdo y un mensaje outbox con clave de deduplicación única. La generación del PDF, el guardado de archivos y la notificación ocurren después del commit mediante puertos de Application; nunca ejecutar esos efectos externos dentro de la transacción SQL.
- Los acuerdos se identifican mediante claves lógicas y nunca exponen rutas físicas. `AdmissionStorage__RootPath` debe apuntar a un volumen durable en producción; conservar la validación que impide escapar de esa raíz.
- En M4, `CreateEnrollmentCommandHandler` debe validar el plan vigente del alumno y ejecutar `EnrollmentEligibilityPolicy`: una correlativa `Strict` faltante bloquea, una `Soft` sólo advierte y una materia aprobada o en curso no puede reinscribirse. Mantener esta regla alineada con `GetEligibleCoursesForStudentQueryHandler`.
- El cupo de `EnrollmentPeriod` representa estudiantes distintos por turno, no filas de materias. Toda inscripción bloquea el período con `UPDLOCK/HOLDLOCK`, revalida actividad, duplicado y capacidad dentro de una transacción serializable; la actualización de cuotas usa el mismo lock y nunca puede bajar de la ocupación actual.
- El alta pública de admisión conserva `[EnableRateLimiting("PublicAdmissionSubmission")]` y verifica `challengeToken` mediante `IAdmissionChallengeVerifier` antes de leer o escribir datos. Particionar por `RemoteIpAddress`, nunca por un `X-Forwarded-For` no validado; los proxies confiables deben normalizar la IP en el borde.
- En M5, cada `User` con rol `Profesor` puede tener como máximo un `Teacher`; `UserId` y `EmployeeNumber` tienen índices únicos. La baja del legajo es lógica, idempotente y auditada con fecha, actor y motivo: no reintroducir delete físico ni adjuntar una navegación `User` no trackeada al insertar `Teacher`.
- En M5, la documentación docente usa `TeacherDocument`, no `StudentDocument` ni documentos de admisión. Cada alta crea una versión nueva por `TeacherId + DocumentType`, expira la anterior `Submitted`/`Approved` y conserva todo el historial. La numeración se serializa bloqueando el legajo y se refuerza con un índice único; no calcular la versión fuera de esa transacción.
- Un documento docente sólo puede revisarse desde `Submitted` hacia `Approved` o `Rejected`; el rechazo exige observación y toda revisión registra fecha y usuario. Aceptar sólo referencias HTTPS o claves lógicas `storage://`, nunca rutas físicas del host.
- En M5, `TeachingPosition` representa el cargo/vacante estable y conserva `TeacherId + IsVacant` sólo como proyección compatible del estado vigente. `TeacherAssignment` es la fuente append-only del historial: asignar/finalizar actualiza ambas estructuras atómicamente bajo lock serializable y nunca elimina el historial.
- Un cargo nuevo debe vincular materia, comisión y ciclo compatibles. No cambiar su definición si ya tuvo asignaciones, no desactivarlo mientras esté ocupado y no usar delete físico. La consulta `/teachers/me/assignments` resuelve el `Teacher` desde el usuario autenticado; nunca acepta un `TeacherId` aportado por el profesor.
- En M6, `AttendanceSession` representa una planilla de una oferta académica —materia, comisión, ciclo y semestre— y conserva el cargo usado para crearla sólo como trazabilidad. La unicidad natural abarca fecha, hora y modalidad entre todos los cargos de esa oferta; `Idempotency-Key` también es único y ambos controles se ejecutan bajo transacción serializable.
- Un Profesor sólo puede crear, consultar, cargar, cerrar o exportar sesiones cubiertas por su historial real de `TeacherAssignment` en la fecha de clase. No autorizar por un `TeacherId`, `CourseId` o `CommissionId` recibido del cliente. Admin puede operar todas las ofertas; Alumno sólo consulta `/attendance/me/summary`, resolviendo su identidad desde la sesión.
- `AttendanceRecord` es único por `AttendanceSession + Enrollment` y la carga masiva hace upsert únicamente para alumnos del roster derivado de inscripción y comisión. `Justified` nunca se acepta en carga: sólo una justificación Admin append-only puede establecerlo, conservando estado previo, actor, fecha, categoría, motivo y evidencia HTTPS o `storage://`.
- El cálculo usa unidades de la sesión: `Present = 1`, `Late = 0.5`, `Absent = 0`; `Justified` queda fuera del denominador. El riesgo compara el resultado de sesiones cerradas contra `CourseApprovalRule.MinimumAttendancePercentage`; no inventar un umbral global cuando la materia no lo define.
- Una sesión cerrada no se edita. Una sesión abierta vence 48 horas después del fin de la clase/día; sólo una reapertura Admin con motivo en `AttendanceSessionReopenings` habilita corrección retroactiva y el siguiente cierre vuelve a bloquearla. No borrar sesiones, registros, justificaciones ni reaperturas para corregir asistencia.
- Las exportaciones de asistencia se generan a través de `IAttendanceReportGenerator`. CSV debe conservar UTF-8 con BOM para Excel y PDF debe devolverse como archivo; no generar documentos en controllers ni exponer rutas físicas.
- En M7, `Gradebook` es único por materia, comisión, ciclo y semestre, además de su `Idempotency-Key`. El Profesor sólo crea o modifica la planilla de un `TeachingPosition` con asignación vigente; no autorizar mediante `TeacherId`, curso o comisión recibidos del cliente. Las evaluaciones pertenecen a la planilla, tienen nombre/orden únicos y sus pesos deben sumar exactamente 100%.
- `GradeEntryRevision` es append-only por evaluación e inscripción: cada corrección expira la revisión vigente y crea la versión siguiente dentro de una transacción serializable. No sobrescribir ni borrar notas históricas. Sólo `Draft` admite carga; `Submitted`, `Approved`, `Published` y `Closed` quedan bloqueados hasta una reapertura Admin con motivo en `GradebookReopenings`.
- El workflow de cursada es `Draft → Submitted → Approved → Published → Closed`. Profesor/Admin pueden cargar y enviar; sólo Admin/Secretaría aprueba, publica, cierra o reabre. El Alumno sólo consulta `/gradebooks/me`, que devuelve únicamente sus propias notas apenas se guardan, en cualquier estado de la planilla (`resultStatus` y `average` son `null` mientras la cursada está pendiente). El cierre calcula promedio ponderado en escala 0–10, redondea a dos decimales y actualiza `Enrollment.FinalGrade/Status` atómicamente según `CourseApprovalRule`; el fallback compatible para regularidad es 6 cuando la regla legacy no define mínimo.
- En M7, `ExamTable` es única por materia, fecha y llamado y también exige idempotencia. El tribunal tiene exactamente un presidente, al menos un vocal y docentes activos sin duplicados. Un Profesor sólo lista/consulta/carga actas de mesas donde integra el tribunal; crear, iniciar acta, publicar y reabrir son operaciones Admin.
- La inscripción a examen es única por mesa e inscripción académica, sólo admite `EnrollmentStatus.Regularized` antes del vencimiento y numera el intento bajo lock serializable. El Alumno sólo puede inscribir su propia `Enrollment`; nunca aceptar un `StudentId` aportado por el cliente como autorización.
- `ExamGradeRevision` conserva versiones append-only y usa `CourseApprovalRule.MinimumFinalExamGrade` —default compatible 6— para validar aprobado/desaprobado. El alumno sólo ve el resultado después de publicar. Al rectificar un acta publicada, restaurar primero `PreviousEnrollmentStatus/PreviousFinalGrade` y luego aplicar la revisión vigente; no dejar una aprobación anterior ni corregir con delete físico.
- En M8, `CertificateRequest` conserva la solicitud y su revisión, mientras `CertificateIssuance` es el ledger histórico inmutable. Los nombres heredados se normalizan mediante `CertificatePolicy`; toda solicitud nueva debe vincularse a una `StudentCareer` activa y validar elegibilidad por tipo. No aceptar un `StudentId` o carrera ajena como autorización, ni emitir solicitudes que no estén `Approved`.
- Las rutas heredadas `/certificates/my` y `/certificates/all` deben conservar el contrato Angular `Pending/Approved/Rejected`: los estados internos `Issuing/Issued` se proyectan como `Approved`, y el progreso real se expone de forma aditiva en `issuance.status`. El filtro legacy `status=Approved` incluye los tres estados internos; no ampliar el enum público sin coordinar el frontend.
- La numeración M8 es una única serie global `CERT-00000001`. Toda emisión toma primero `CertificateSequences(1)` con `UPDLOCK/HOLDLOCK`, y recién después bloquea solicitud y lee datos académicos dentro de una transacción serializable. Este orden global evita deadlocks; no invertirlo ni calcular `MAX + 1`. Secuencia, snapshot y ledger se confirman juntos.
- PDF y almacenamiento de certificados ocurren después del commit mediante `ICertificatePdfGenerator` e `IFileStorage`. Si fallan, la emisión queda `Failed` y se reintenta con la misma reserva; nunca asignar otro correlativo. Al quedar `Ready`, guardar SHA-256 y marcar la solicitud `Issued`. La descarga recalcula el hash y sólo admite Admin o el `UserId` propietario.
- Los certificados emitidos, snapshots y correlativos no se borran ni sobrescriben. Las rutas físicas nunca cruzan HTTP; exponer sólo `PublicId`, clave lógica y endpoint de descarga. Cualquier futura revocación debe ser compensatoria y append-only.
- En M9, `FinancialConcept`, `FinancialRate`, `FinancialBenefit`, `BillingPlan` y sus ítems son configuración mutable; `StudentDebt` y `DebtGenerationBatch` son evidencia histórica append-only. Toda deuda guarda snapshot de tarifa, recargo, beneficio e importe final. Cambiar conceptos, tarifas o beneficios nunca recalcula una deuda emitida; ajustes futuros deben ser movimientos compensatorios de M10.
- Todos los importes financieros iniciales son ARS `decimal(18,2)` y se redondean a dos decimales con `MidpointRounding.AwayFromZero`. El cálculo aplica primero recargo por vencimiento y luego exactamente un descuento o beca, el de mayor importe; ante empate se prioriza la beca. Una beca sólo es elegible si existe un `StudentScholarship` `Granted`, vigente y del ciclo correspondiente.
- La generación M9 deriva destinatarios desde las `StudentCareer` activas de la carrera del plan; nunca recibe listas de `StudentId` del cliente. `/finance/debts/me` resuelve al alumno desde `CurrentUser`; la consulta por `studentId` es exclusivamente Admin.
- La generación masiva toma primero el rango de `Idempotency-Key` y después bloquea la fila de `BillingPlan` mediante `UPDLOCK/HOLDLOCK`, dentro de una transacción serializable. No invertir este orden. `DebtGenerationBatch.IdempotencyKey` y la unicidad natural `StudentCareerId + BillingPlanItemId` deben seguir reforzadas por índices únicos: la misma clave devuelve el lote previo y otra clave para un plan ya emitido entra en conflicto.
- En M10, `Payment` es el ledger principal; `PaymentAllocation`, `PaymentReconciliation` y `PaymentReversal` conservan imputación y movimientos compensatorios append-only. No editar ni eliminar pagos confirmados, conciliaciones o reversas. Una corrección restaura saldos mediante una única reversión total auditada.
- Todo borrador M10 identifica al alumno por DNI normalizado y distribuye exactamente el importe ARS entre deudas propias distintas. Validar pertenencia, estado y saldo al crear, y volver a validar el sobrepago después de bloquear las deudas al confirmar o aprobar una transferencia.
- Efectivo, débito y crédito impactan la deuda al confirmar. Una transferencia exige referencia externa, queda `PendingReconciliation` y no reserva saldo; aprobarla puede entrar en conflicto si otro pago consumió el saldo mientras estaba pendiente. Rechazarla exige una nota y nunca modifica la deuda.
- La confirmación M10 exige `Idempotency-Key` de 8–100 caracteres. Dentro de la transacción serializable se toma primero el rango de esa clave y después la fila del pago; el índice único filtrado en `Payments.confirmation_idempotency_key` es obligatorio. La misma clave para el mismo pago devuelve el resultado previo; usarla en otro pago responde conflicto.
- Confirmación, conciliación y reversión bloquean primero el pago y luego sus `StudentDebt` en orden ascendente mediante `UPDLOCK/HOLDLOCK`. Mantener ese orden global, recargar los valores trackeados después del lock y aplicar deuda/pago/auditoría en el mismo commit. No mover locks o transacciones a controllers.
- `/payments/me` deriva el alumno desde el usuario autenticado; nunca acepta un `StudentId` del cliente. Alta, confirmación, conciliación, reversión e historial por `studentId` son Admin. Los cuatro medios se obtienen del catálogo persistido; no hardcodear sus IDs en casos de uso o clientes.
- En M11, cada nuevo pago confirmado debe tener exactamente un `Receipt`. La reserva de `ReceiptSequence(1)`, el snapshot y el ledger ocurren en la misma transacción serializable que confirma el pago o aprueba la transferencia, después de bloquear pago y deudas. La secuencia usa `UPDLOCK/HOLDLOCK`; no usar `MAX + 1`, series paralelas ni reservar antes de validar/aplicar las deudas.
- `Receipt` es evidencia histórica inmutable. El número global usa `REC-00000001`; una reversión del pago no elimina ni reescribe el recibo. Una transferencia `PendingReconciliation` o rechazada no tiene comprobante. Los pagos M10 históricos no se backfillean implícitamente; un reintento idempotente de confirmación/conciliación puede completar la reserva faltante.
- PDF y almacenamiento M11 ocurren después del commit mediante `IReceiptPdfGenerator` e `IFileStorage`. Un fallo deja `Failed` y debe reintentarse sobre el mismo correlativo; `Ready` exige SHA-256. Nunca ejecutar filesystem dentro de la transacción, exponer rutas físicas ni generar documentos desde el controller.
- `/receipts` y la regeneración son Admin. Detalle/descarga permiten Admin o alumno propietario; `/students/me/receipts` siempre deriva identidad desde `CurrentUser`. La descarga recalcula el hash. `FiscalCae` y `FiscalQrData` permanecen opcionales hasta una integración fiscal explícita.
- SQL Server y el volumen que contiene `AdmissionStorage__RootPath` forman una única unidad de backup/restore. En Docker productivo conservar `backend_files:/app/data/files` y seguir [BACKUP_RECEIPTS.md](docs/BACKUP_RECEIPTS.md); no respaldar sólo la base ni eliminar el volumen como cleanup rutinario.
- Consultas de sólo lectura usan `AsNoTracking` y proyección cuando no se necesita el grafo completo. Evitar N+1 y `Include` indiscriminado.
- No usar `EnsureCreated` ni editar migraciones aplicadas. Todo cambio de esquema se realiza con una migración EF y prueba de upgrade/backfill.
- Entidades históricas, pagos, recibos, notas aprobadas y auditorías son append-only o se corrigen mediante una operación compensatoria; no mediante delete físico o sobrescritura silenciosa.

## Contratos HTTP y errores

- Preservar rutas, payloads, códigos y respuestas ya consumidos por Angular. Los cambios en v1 deben ser aditivos salvo aprobación explícita de un breaking change.
- Controllers protegidos heredan de `ApiControllerBase` y delegan autorización según la política vigente; no deben leer claims o tokens de formas nuevas e incompatibles.
- No agregar `try/catch` repetidos a controllers nuevos. Las excepciones conocidas deben mapearse centralmente en middleware; sólo conservar manejo local cuando sea necesario para compatibilidad de un endpoint existente.
- Validar forma y campos básicos en el borde HTTP; validar reglas de negocio y relaciones en Application/Domain.
- Propagar `CancellationToken` desde controller hasta EF o el adaptador externo.
- No documentar seguridad sólo en Swagger: cada permiso debe estar implementado y cubierto por pruebas 401/403.
- No exponer stack traces, entidades EF, secretos, tokens ni rutas físicas de almacenamiento.

## Excepciones heredadas controladas

Estas excepciones existen hoy y no deben usarse como ejemplo:

- `CalendarController` inyecta `AppDbContext` y contiene consultas/escrituras. No agregarle nuevas operaciones de esa forma; al modificar su comportamiento, extraer el caso de uso a Application y la persistencia a Infrastructure.
- `Program.cs` resuelve `AppDbContext` para migrar durante el arranque. Es una excepción válida del composition root, no una autorización para usar EF en otros archivos de API.
- `StudentManagementService` implementa muchos casos de uso desde Infrastructure. No agregar allí M4–M11; crear handlers y servicios por módulo. Separarlo sólo mediante refactor cubierto por regresión.
- Varios repositorios existentes llaman `SaveChangesAsync` internamente. No copiar ese patrón en flujos multi-entidad; encapsular la atomicidad con Unit of Work y migrar repositorios sólo cuando el caso de uso lo requiera y tenga pruebas.
- Los formatos de error actuales son mixtos. Mantener compatibilidad en endpoints existentes y usar el mapeo central acordado para endpoints nuevos.

Toda excepción arquitectónica nueva requiere motivo escrito en esta sección, alcance mínimo, prueba que la proteja y una condición clara para retirarla. Si no se documenta, no se acepta.

### Validación automática con ArchUnitNET

`tests/AcademiaDigital.ArchitectureTests/` es la especificación ejecutable de las dependencias de esta sección. Actualmente valida:

- que Domain no dependa de Application, Infrastructure ni API;
- que Application no dependa de Infrastructure ni API;
- que Infrastructure no dependa de API;
- que los controllers no dependan de Infrastructure, salvo la excepción exacta de `CalendarController`;
- que las capas `AcademiaDigital.*` no formen ciclos.

El workflow independiente `.github/workflows/architecture.yml` ejecuta estas reglas en cada pull request o push a `main` que afecte el backend, además de permitir ejecución manual. Las pruebas deben correr en Debug porque ArchUnitNET analiza los binarios compilados. Toda modificación de límites o excepción debe actualizar en conjunto estas pruebas y este documento; no se deben debilitar reglas para hacer pasar una desviación no aprobada.

## Control anti-deriva antes de cerrar una tarea

Revisar en cada cambio de backend:

1. Ningún proyecto agregó una referencia contraria a la dirección permitida.
2. Domain y Application no importan EF Core, ASP.NET Core, SQL Client ni Infrastructure.
3. Ningún controller nuevo usa `AppDbContext`, `DbSet`, SQL o un repositorio concreto.
4. Las reglas nuevas están en Domain/Application, no escondidas en controllers o adaptadores.
5. Los flujos multi-entidad tienen una transacción explícita e idempotencia cuando corresponda.
6. Ninguna entidad Domain se serializa directamente como contrato HTTP.
7. La vertical slice incluye DI, migración y pruebas proporcionales al riesgo.
8. No se amplió una excepción heredada ni se introdujo un segundo patrón para resolver el mismo problema.

Búsquedas rápidas desde `backend-dotnet/`:

```powershell
dotnet test tests/AcademiaDigital.ArchitectureTests/AcademiaDigital.ArchitectureTests.csproj -c Debug
dotnet list src/AcademiaDigital.Application/AcademiaDigital.Application.csproj reference
dotnet list src/AcademiaDigital.Infrastructure/AcademiaDigital.Infrastructure.csproj reference
dotnet list src/AcademiaDigital.API/AcademiaDigital.API.csproj reference
rg -n "Microsoft.EntityFrameworkCore|Microsoft.Data.SqlClient|AcademiaDigital.Infrastructure|Microsoft.AspNetCore" src/AcademiaDigital.Domain src/AcademiaDigital.Application
rg -n "AppDbContext|Microsoft.EntityFrameworkCore" src/AcademiaDigital.API/Controllers
```

La segunda búsqueda debe quedar sin resultados. En la tercera sólo está tolerada temporalmente la excepción registrada de `CalendarController`; cualquier coincidencia nueva es deriva arquitectónica.

Ubicaciones importantes:

- [Roadmap aprobado M4–M11](docs/ROADMAP_M4_M11.md). M1–M3 son el baseline estable, M4–M11 están cerrados para el MVP y el trabajo continúa en estabilización/release.
- [Guía funcional M4–M11 para frontend](docs/GUIA_FUNCIONAL_M4_M11_FRONTEND.md): actores, casos de uso, estados, funcionalidades, flujos integrados, brecha Angular y orden recomendado de integración.
- [Reporte de cobertura de calidad y arquitectura](docs/COBERTURA_CALIDAD_ARQUITECTURA.md): matriz de controles, herramientas, alcance, estado y brechas.
- [Matriz endpoint–permiso–test](docs/API_COVERAGE_MATRIX.md): inventario de las operaciones Swagger, guards efectivos y evidencia automatizada.
- [Evidencia M7 calificaciones y mesas](tests/api-regression/analysis/m7-grades-2026-08-22.md): alcance, defecto de contrato detectado y resultados ejecutados.
- [Evidencia M8 certificados](tests/api-regression/analysis/m8-certificates-2026-08-22.md): alcance, concurrencia, PDF, autorización y resultados ejecutados.
- [Evidencia M9 cobros y conceptos](tests/api-regression/analysis/m9-finance-2026-08-24.md): alcance financiero, concurrencia, migración y regresión integrada ejecutada.
- [Evidencia M10 pagos](tests/api-regression/analysis/m10-payments-2026-08-24.md): medios, imputación, conciliación, reversión, locks, migración y regresión integrada ejecutada.
- [Evidencia M11 recibos](tests/api-regression/analysis/m11-receipts-2026-08-24.md): correlativo, atomicidad, PDF/hash, autorización, migración y regresión integrada ejecutada.
- [Backup y restauración de recibos](docs/BACKUP_RECEIPTS.md): procedimiento coordinado para SQL Server y archivos persistentes.
- Unit tests de reglas: `tests/AcademiaDigital.Domain.UnitTests/` y `tests/AcademiaDigital.Application.UnitTests/`.
- Pruebas ejecutables de arquitectura: `tests/AcademiaDigital.ArchitectureTests/ArchitectureDependencyTests.cs`.
- Workflow de arquitectura: `../.github/workflows/architecture.yml`.
- Entrada y registro de DI: `src/AcademiaDigital.API/Program.cs`.
- Registro de repositorios/infraestructura: `src/AcademiaDigital.Infrastructure/DependencyInjection.cs`.
- Contexto y configuraciones EF: `src/AcademiaDigital.Infrastructure/Persistence/`.
- Migraciones: `src/AcademiaDigital.Infrastructure/Migrations/`.
- Contratos HTTP: controllers en `src/AcademiaDigital.API/Controllers/` y DTOs en `src/AcademiaDigital.Application/DTOs/`.
- Reglas académicas puras: `src/AcademiaDigital.Domain/Services/`.
- Análisis detallado de contratos y defectos: `tests/api-regression/analysis/backend-analysis.md`.

## Funcionalidad implementada

- Autenticación y sesión: registro, login, logout, checkSession, recuperación/cambio de contraseña y perfil.
- Administración de usuarios, roles y estado activo.
- Carreras, materias, planes de estudio, materias por plan y correlatividades.
- Estudiantes multi-carrera, plan vigente, progreso/elegibilidad y asignaciones académicas.
- Períodos e inscripciones, cupos configurables, reportes y bajas.
- Comisiones y calendario académico.
- Certificados.
- Gestión estudiantil módulo 3: estado/historial, legajo, documentos, becas y campos personalizados.
- M4 MVP completado: formulario público configurable con antiabuso, cupo transaccional aislado por comisión/turno, espera FIFO, expiración/promoción, rematriculación anual, correlativas estrictas, documentación, acuerdos PDF/outbox, administración Admin e historial append-only.
- M5 MVP completado: legajo/baja, documentos versionados, cargos/vacantes y asignaciones históricas con consulta propia aislada están implementados y cubiertos.
- M6 MVP completado: sesiones por hora/día, carga masiva idempotente, porcentajes/riesgo, justificaciones, cierre/reapertura, consultas aisladas y exportaciones CSV/PDF están implementados y cubiertos.
- M7 MVP completado: planillas ponderadas, notas versionadas, aprobación/publicación/cierre, consulta propia, mesas, tribunal, inscripciones, llamados, actas y rectificación compensatoria están implementados y cubiertos.
- M8 MVP completado: siete tipos de certificados, solicitudes/revisión, correlativo global, snapshot, PDF/hash, emisión reintentable, historial y descarga autorizada están implementados y cubiertos.
- M9 MVP completado: conceptos, tarifas, beneficios, planes/cuotas, deuda con snapshot, generación idempotente y consultas Admin/propietario están cubiertos por unitarios, migración y regresión API integrada.
- M10 MVP completado: cuatro medios, borradores por DNI, pagos parciales/multiconcepto, confirmación idempotente, conciliación manual, reversión append-only e historial Admin/propietario están cubiertos por unitarios, migración y regresión API integrada.
- M11 MVP completado: recibo automático por pago confirmado, correlativo global, snapshot, PDF/SHA-256 reintentable, historial inmutable, descarga autorizada y backup coordinado están cubiertos por unitarios, migración y regresión API integrada.

Modelo académico relevante:

```text
User (Alumno) 1--1 Student
                    `-- StudentCareer (una membresía por carrera)
                          |-- StudentStudyPlan
                          |-- StudentAcademicAssignment
                          `-- Enrollment

User (Profesor) 1--1 Teacher
                      |-- TeacherDocument (versiones append-only por tipo)
                      `-- TeacherAssignment --> TeachingPosition --> Course + Commission + ciclo

AttendanceSession --> Course + Commission + ciclo + TeachingPosition de origen
       |-- AttendanceRecord --> Enrollment + Student
       |       `-- AttendanceJustification (append-only)
       `-- AttendanceSessionReopening (auditoría append-only)

Gradebook --> Course + Commission + ciclo + TeachingPosition
     |-- GradebookEvaluation
     |     `-- GradeEntryRevision --> Enrollment + Student
     `-- GradebookReopening (auditoría append-only)

ExamTable --> Course + fecha + llamado
     |-- ExamTribunalMember --> Teacher
     |-- ExamRegistration --> Enrollment + Student
     |       `-- ExamGradeRevision (versiones append-only)
     `-- ExamTableReopening (auditoría append-only)

CertificateRequest --> User + StudentCareer + tipo/estado/revisión
       `-- CertificateIssuance (ledger inmutable) --> snapshot + PDF/SHA-256 + emisor
CertificateSequence(1) --> correlativo global y orden raíz de locks

BillingPlan --> Career + BillingPlanItem --> FinancialConcept + vencimiento
FinancialRate --> FinancialConcept + Career + ciclo + condición opcional
FinancialBenefit --> descuento/beca + vigencia + filtros
DebtGenerationBatch --> BillingPlan + Idempotency-Key
       `-- StudentDebt --> Student + StudentCareer + BillingPlanItem + snapshot inmutable

Payment --> Student + PaymentMethod + estado/auditoría
     |-- PaymentAllocation --> StudentDebt
     |-- PaymentReconciliation (append-only, sólo transferencia)
     |-- PaymentReversal (movimiento compensatorio append-only)
     `-- Receipt (ledger inmutable) --> snapshot + PDF/SHA-256 + emisor
ReceiptSequence(1) --> correlativo global REC y lock transaccional
```

`Student.CareerId` conserva la carrera principal; `StudentCareers` es la fuente de membresías activas multi-carrera. Planes, asignaciones e inscripciones deben operar mediante la membresía correcta y preservar atomicidad.

## Convenciones para cambios

- Usar async de extremo a extremo y propagar `CancellationToken` cuando la firma lo permita.
- Registrar todo handler/use case nuevo en `Program.cs`; registrar repositorios y servicios de infraestructura en `DependencyInjection.cs`.
- Para una entidad persistente nueva, actualizar en conjunto entidad, `DbSet`, configuración EF, repositorio/puerto si corresponde y migración.
- No editar manualmente archivos `*.Designer.cs` ni `AppDbContextModelSnapshot.cs`; generarlos con EF Core.
- Conservar el formato de errores existente mientras no se haga un refactor explícito: el middleware produce `{ success: false, msg }`, pero algunos controllers aún usan `ProblemDetails`.
- No asumir que el candado global de Swagger implica autorización. La seguridad real se aplica principalmente en controllers y `ActiveSessionMiddleware`; el proyecto no usa el pipeline estándar `UseAuthentication()`/`UseAuthorization()`.
- No incluir secretos reales. `appsettings.Development.json` contiene credenciales sólo para desarrollo local; producción debe usar variables `ConnectionStrings__DefaultConnection` y `Jwt__SecretKey`.
- La imagen productiva restaura y publica sólo `AcademiaDigital.API.csproj`; mantener `bin/`, `obj/`, tests, documentación y archivos de entorno fuera del contexto mediante `.dockerignore` para no mezclar artefactos del host con el build Linux.
- No modificar ni descartar cambios no relacionados del frontend o de otros colaboradores.

## Base de datos y migraciones

La API ejecuta `Database.MigrateAsync()` al arrancar y reintenta mientras SQL Server de Docker inicia. Existe un fallback heredado que, ante el mensaje `already an object named`, ejecuta `EnsureDeletedAsync()` y recrea la base. Tratarlo como un riesgo: no provocar ni ampliar ese comportamiento sin una decisión explícita, especialmente contra datos no descartables.

Comandos desde `backend-dotnet/`:

```powershell
dotnet ef migrations add <Nombre> --context AppDbContext --project src/AcademiaDigital.Infrastructure --startup-project src/AcademiaDigital.API
dotnet ef database update --context AppDbContext --project src/AcademiaDigital.Infrastructure --startup-project src/AcademiaDigital.API
dotnet ef migrations list --context AppDbContext --project src/AcademiaDigital.Infrastructure --startup-project src/AcademiaDigital.API
```

Usar `dotnet-ef` **8.x** (el README fija 8.0.13). Revisar siempre el SQL/model snapshot generado antes de dar una migración por válida.

## Verificación mínima

Desde `backend-dotnet/`:

```powershell
dotnet test tests/AcademiaDigital.Domain.UnitTests/AcademiaDigital.Domain.UnitTests.csproj -c Release
dotnet test tests/AcademiaDigital.Application.UnitTests/AcademiaDigital.Application.UnitTests.csproj -c Release
dotnet test tests/AcademiaDigital.ArchitectureTests/AcademiaDigital.ArchitectureTests.csproj -c Debug
dotnet build AcademiaDigital.sln
dotnet build AcademiaDigital.sln -c Release
```

Si cambian contratos, persistencia o reglas de negocio, validar además la suite de API:

```powershell
cd tests/api-regression
npm.cmd run typecheck
npm.cmd run test:api:smoke
# o npm.cmd run test:api para la regresión completa
```

La suite completa requiere su `.env`, Docker y una base descartable. `npm.cmd run e2e:reset` y `docker compose down -v` eliminan volúmenes/datos: sólo ejecutarlos cuando el alcance destructivo esté confirmado. Para detalles, leer `tests/api-regression/README.md`.

## Deudas y riesgos conocidos

- Careers, Courses, StudyPlans y StudyPlanCourses están expuestos sin control de sesión, aunque Swagger muestre Bearer global.
- Enrollment ya valida el plan vigente, correlativas estrictas, materias aprobadas/en curso y cupos concurrentes por turno; todavía no expone advertencias `Soft` en la respuesta de inscripción.
- El challenge de admisión usa `Disabled` por defecto para compatibilidad local. Producción debe configurar `AdmissionAntiAbuse__Challenge__Mode=Turnstile` y `AdmissionAntiAbuse__Challenge__Secret`; `StaticToken` se reserva para E2E o entornos controlados. Detrás de un reverse proxy, la IP original se normaliza en `Observability/ObservabilityExtensions.cs` sólo si `ReverseProxy__TrustForwardedHeaders=true` (último salto de `X-Forwarded-For`, `ForwardLimit = 1`). Activarlo únicamente donde el backend no publique puertos y sólo lo alcance el proxy (hoy, Beanstalk: ALB → nginx → backend); en local queda apagado.
- Los valores de turno no están normalizados: Commission usa inglés y Enrollment usa español.
- Swagger no describe con precisión todos los guards ni todos los contratos de respuesta/error.
- El adaptador actual de notificaciones de admisión escribe un artefacto local idempotente; todavía debe reemplazarse/configurarse un proveedor real para email. El procesamiento outbox se dispara explícitamente por un endpoint Admin y requiere un worker programado para operación autónoma.
- El almacenamiento local de acuerdos, certificados y recibos es efímero si no se configura `AdmissionStorage__RootPath` sobre un volumen persistente; comparten el adaptador `IFileStorage`. El compose productivo ya monta `backend_files`, pero despliegues alternativos deben proveer persistencia equivalente y backup coordinado.
- La cobertura funcional .NET tiene 291 unit tests sobre M4–M11; todavía no hay integration tests .NET dedicados de persistencia fuera de la regresión API/SQL Server, que pasa 34/34 con M11 incluido.
- Swagger/Scalar quedan habilitados por defecto (también con `ASPNETCORE_ENVIRONMENT=Production`, que usa el docker-compose local); el despliegue en Beanstalk los apaga con `Swagger__Enabled=false`. Otros despliegues deben definir esa variable.
- `IFileStorage` tiene dos adaptadores elegidos por `Storage:Provider` (`FileStorageRegistration`): `LocalFileStorage` (por defecto, disco) y `S3FileStorage` (`Storage:Provider=S3`, bucket `Storage:S3:Bucket`, prefijo `Storage:S3:Prefix`). Beanstalk usa S3 porque corre varias instancias; con disco local un archivo generado en una instancia no existe en las otras. Las claves lógicas son las mismas en ambos adaptadores. Finance replica el mismo patrón en su propia Infrastructure.
- `StudentManagementService.cs` concentra muchas responsabilidades y merece separación gradual, acompañada por pruebas.
- Varios repositorios llaman `SaveChangesAsync` internamente; al crear flujos multi-entidad, comprobar límites transaccionales y evitar persistencia parcial.

No corregir estas deudas incidentalmente dentro de una tarea no relacionada. Si un cambio las afecta, documentar el alcance y agregar una prueba de regresión.

## Multitenant (una base por institución)

- La institución original es ITSC (`Tenancy:DefaultSlug`, base = la de `DefaultConnection`, sin mover datos). Cada institución nueva tiene su base `academiadigital_<slug>` en el mismo servidor; la base de control (`<DefaultDatabase>_control`, `ControlDbContext`, migraciones en `Migrations/Control`) guarda `Tenants` y `TenantDomains`.
- `TenantResolutionMiddleware` resuelve la institución por el header `X-Tenant` (host del navegador, lo agrega Angular) o el host de `Origin`; sin ninguno usa la institución por defecto; un host informado y desconocido responde 404 (loopback cae en la por defecto). `AppDbContext` se arma por request con la base de esa institución; sin institución resuelta falla (nunca asume una base). El aislamiento lo da la base separada, no el header.
- Alta: `POST /api/v1/platform/tenants` (y `GET`), protegida con `X-Platform-Key` = `Platform:AdminKey` (sin valor o < 16 caracteres = 404). Crea la base, aplica migraciones, siembra el admin y registra el tenant al final (reintentable). Pantalla Angular: `/platform`. `GET /api/v1/tenant/current` devuelve nombre y slug.
- Archivos: `TenantFileStorage` antepone `tenants/<slug>/` salvo en la institución por defecto. Certificados usan el nombre de la institución; el logo embebido es solo del ITSC.
- Limitaciones: Finance (microservicio) no es multitenant, el cliente lo omite para instituciones no por defecto; no hay baja/edición de instituciones; varias instancias arrancando a la vez pueden competir al migrar (igual que antes).
- Los comandos `dotnet ef` necesitan `--context AppDbContext` o `--context ControlDbContext`.

## Últimos cambios relevantes

- **2026-12-15 — v1.29.0, horario fijo por comisión:** tablas nuevas `CourseSectionSchedules` (1 a 1 con `CourseSections`: starts_on, ends_on) y `CourseSectionScheduleBlocks` (day_of_week 0 domingo a 6 sábado, start_time, end_time, units), migración `AddCourseSectionSchedules` (solo tablas nuevas). Reglas en `CourseSchedulePolicy` (fechas del ciclo, 1 a 14 franjas, sin superposición). `GET /attendance/schedules` y `GET/PUT/DELETE /attendance/positions/{id}/schedule`: edita Administración o el docente con asignación vigente; el PUT reemplaza todas las franjas. No genera ni modifica `AttendanceSessions`: el frontend lo usa para completar «Nuevos días». Las horas en el frontend usan `input[appTime24]` (`core/dates/time-input.directive.ts`), no `type="time"`. Verificado: Domain 299/299, Application 200/200, ArchUnitNET 8/8; migración aplicada solo en la base local.
- **2026-12-15 — v1.29.0, importación directa de planillas de notas:** solo frontend, sin endpoints ni migraciones nuevas. `features/grades/import-gradebook-dialog` (visible con `ManageGrades`) usa `core/utils/grades-import.ts`: `describeGradeFile` (materia, carrera, ciclo y columnas con datos), `planEvaluations` (instancias a crear o agregar, respetando el mínimo de 4 o 2) y `prepareGrades` (descarta lo que `EnsureRecoveriesAllowed` rechazaría y lo que no cambió). Guarda con los endpoints existentes: crear planilla, editar instancias, `PUT grades` y, opcional y solo Administrador, la condición. No es atómico entre pasos: si falla el guardado de notas, la planilla queda creada y se reintenta. Las planillas exportadas (`Calificaciones_*.xls`) tienen datos personales y están en `.gitignore`. Verificado: frontend 118/118 y prueba en navegador contra el entorno local (alta, reimportación sin cambios, alumno inexistente, condición del archivo).
- **2026-12-15 — v1.28.0, período de las materias (anual o cuatrimestre):** `GradebookDto`, `StudentGradebookDto`, `CourseDiffItemDto` y `GET /calendar/my-sections` suman `IsAnnual`. `Create/UpdateCourseSectionCommandHandler` toman el régimen de `IStudyPlanCourseRepository.IsAnnualInActivePlanAsync` (plan vigente); si la materia no está en el plan, vale lo pedido. Anual implica `Semester = 1`. El CSV de planes acepta `semester = A` o la columna opcional `is_annual`. `AddCourseToStudyPlanRequest.IsAnnual` es opcional: al editar sin enviarlo se conserva. El snapshot del certificado suma `IsAnnual` (los anteriores se leen como `false`). En el frontend, usar siempre `periodLabel(semester, isAnnual)`. Sin migración propia. Verificado junto con Tesorería: Application 197, Domain 295, ArchUnitNET 8, frontend 112, y alta de comisión y CSV por API local.
- **2026-12-15 — v1.28.0, pagos informados por el alumno y cuentas para transferir:** entidades nuevas `StudentPaymentReport` (concepto `PaymentConceptType`, medio `PaymentChannel`, importe, fecha, comprobante opcional en `IFileStorage` bajo `payment-reports/<studentId>/`, verificación con fecha y actor, y `CreatedByUserId` cuando lo registra Tesorería) e `InstitutionPaymentAccount` (alias y/o CBU/CVU de 22 dígitos, baja lógica con `IsActive`). `CertificateRequest` suma `PaymentVerifiedAt/ByUserId` y `SetPaymentVerified` (solo tipos con arancel). Migración `AddStudentPaymentReportsAndAccounts` (dos tablas con CHECK, dos columnas y FK en `CertificateRequests`; sin backfill). `PaymentReportsController` (`/api/v1/payment-reports`, área `ManageTreasury`): el alumno informa (`POST`, multipart), lista (`GET /me`) y adjunta (`POST /{id}/receipt`); la identidad sale de la sesión y un informe ajeno responde 404. Tesorería consulta `GET /history?search=` (une informes y aranceles de certificados, ordena por último evento y busca sin tildes en memoria), marca `PUT /history/{Report|Certificate}/{id}/verification`, registra cobros `POST /treasury` (nacen verificados) y administra `POST|PUT /accounts`; `GET /accounts` devuelve solo las activas a quien no es personal. "Verificado" es una marca: no impacta `StudentDebt` ni emite `Receipt` de Finanzas. El histórico carga todo en memoria: si el volumen crece, paginar y filtrar en SQL. Verificado: Domain 295/295, Application 187/187, ArchUnitNET 8/8, frontend 110/110 y prueba local contra PostgreSQL (migración al arrancar, 400 por CBU inválido y fecha futura, 403 de alumno al histórico y de admin al informar, 401 sin sesión, 404 al comprobante ajeno, alta, carga posterior y lectura del comprobante, cobro en efectivo visible para el alumno, verificar y deshacer).
- **2026-12-15 — v1.25.0, asistencias editables por Administración y J del docente:** `AttendancePolicy.EnsureEditable(session, nowUtc, isAdministration)`: Administración saltea la ventana de 48 horas, pero un día cerrado sigue exigiendo reapertura. `SaveAttendanceRecordsCommand` pasa `IsAdmin` a la política. `POST /api/v1/attendance/records/{recordId}/justifications` pasa a `RequireAdminOrProfessor()`; `JustifyAttendanceRecordCommand` suma `IsAdmin` y, si no es Administración, exige que el docente gestione la comisión (`EnsureCanManageSession`) y que el día esté abierto. `GET /api/v1/academic-map` agrega `studentIds` por curso y `currentStudentCount` por materia (inscriptos que además tienen asignación vigente a ese curso), para la vista «Actuales» del mapa; `studentCount` sigue siendo el histórico. Sin migraciones. Verificado: Domain 281/281, Application 181/181, ArchUnitNET 8/8, frontend 107/107.
- **2026-12-15 — v1.23.0, mapa académico:** `GET /api/v1/academic-map?academicYear&campusId` (`AcademicMapController`, área `ManageCareers`, solo personal; sin año usa el de UTC-3). `StudentManagementService.GetAcademicMapAsync` arma carrera → plan → curso (división) → materia (comisión) con pocas consultas agregadas: alumnos del plan y del curso por asignaciones académicas vigentes, alumnos de la materia por inscripciones no retiradas y docente de la comisión. Cada curso cuelga del plan al que pertenece la mayoría de sus alumnos (si no tiene alumnos, del plan vigente de versión más alta). El frontend lo dibuja en `features/admin/career-flow-map` (layout puro en `flow-layout.ts`, con tests). Sin migraciones. Verificado: Domain 279/279, Application 179/179, ArchUnitNET 8/8, frontend 83/83.
- **2026-12-15 — v1.22.0, escuela nueva con cursos y materias:** `StudentManagementService.SaveCampusAsync`, al crear una escuela (no al editarla), agrega para cada carrera activa con plan vigente (el de versión más alta) un curso por año del plan y turno (Mañana y Noche) del ciclo en curso (UTC-3), y en cada curso una comisión vacante Titular de 30 cupos por materia activa de ese año. Todo en el mismo `SaveChanges`. Si el código del curso ya existe en otra escuela, se le agregan las iniciales de la escuela («DS-1M-2026-SN»); el nombre lleva el de la escuela para no chocar con el índice único. Sin migraciones.
- **2026-12-15 — v1.22.0, regla de llegadas tarde por docente:** tabla nueva `TeacherLatenessRules` (migración `AddTeacherLatenessRules`: teacher_id, lates_per_absence con CHECK 2 o 3, effective_from, índice único teacher_id + effective_from). `AttendancePolicy.Calculate` ahora recibe la fecha de cada registro y el historial de reglas: tarde cuenta como presente y cada grupo completo de N tardanzas resta una unidad, con N la regla vigente en la fecha (los grupos no cruzan un cambio; sin regla, N = 2). Antes cada tardanza valía 0,5, así que los porcentajes con tardanzas sueltas suben. Endpoints `GET/PUT /attendance/positions/{id}/lateness-rule` (Admin, o el docente que tiene o tuvo la comisión); la regla se guarda para el docente titular de la comisión desde hoy (UTC-3). El frontend replica el cálculo en `core/utils/attendance-math.ts`. Verificado: Domain 279/279, Application 179/179, ArchUnitNET 8/8; la migración no se aplicó en ninguna base.
- **2026-12-15 — v1.22.0, sin turno Tarde y sin inscripción para personal:** `EnrollmentCapacityPolicy.EnsureValidShift` rechaza «Tarde» (la constante queda solo para leer datos viejos) y `EnsureValidQuotas` exige cupos de Tarde en 0; la cobertura de cursos ya no pide Tarde y `StudentManagementService` no acepta cursos en Tarde. `POST /enrollments` responde 403 si el rol no es Alumno. Sin migraciones. Verificado: Domain 273/273, Application 175/175, ArchUnitNET 8/8.
- **2026-12-15 — v1.22.0, permiso de examen sin id de inscripción:** `CreateCertificateRequestUseCase` completa `examRegistrationId` con `ICertificateRequestRepository.FindNextOpenExamRegistrationIdAsync` (mesa `Open` con fecha desde ahora, la más próxima, filtrada por carrera si viene) cuando el permiso de examen llega sin él; si no hay ninguna, 409 con mensaje claro. El botón de /app/certificates no manda el id. Sin migraciones. Verificado: Application 173/173, ArchUnitNET 8/8.
- **2026-12-15 — v1.21.0, fechas de instancias no pasadas:** `GradebookPolicy.EnsureDateNotInPast` rechaza (400) una fecha nueva o cambiada anterior a hoy en `UpdateGradebookEvaluationsCommandHandler`; la fecha ya guardada se acepta igual. Se valida antes de tocar el orden de las instancias. "Hoy" sale de `GradebookPolicy.InstitutionToday` (UTC-3 fijo, Argentina no tiene horario de verano), no de la fecha UTC. Las mesas de examen ya rechazaban fechas pasadas en `ExamTablePolicy.EnsureCanCreate`. Sin migraciones. Verificado: Domain 272/272, Application 169/169, ArchUnitNET 8/8.
- **2026-12-15 — v1.21.0, el alumno ve sus notas apenas se guardan:** `GET /gradebooks/me` deja de filtrar por `Published`/`Closed` (al reabrir una planilla el alumno perdía las parciales y solo quedaba la nota final); `resultStatus`, `average` y `publishedAt` pasan a ser anulables (antes una cursada incompleta salía como `Failed`), incluye la condición asignada aunque no haya notas, y `academic-progress` agrega `enrollmentSemester` (aditivo). Sin migración. Verificado: Domain 270/270, Application 160/160, ArchUnitNET 8/8 y circuito completo contra una copia de la base local en PostgreSQL. La regresión API se actualizó pero no se ejecutó.

- **2026-12-15 — v1.19.0, plan de estudios dinámico, comprobante de certificado y nombre institucional:** `StudyPlan` guarda un archivo propio opcional (`diagram_*`, migración `AddStudyPlanDiagramFile`); `StudyPlanDiagramsController` (`GET|PUT|DELETE /careers/{c}/study-plans/{p}/diagram`): GET con sesión, PUT/DELETE solo `ManageCareers`. Cada subida usa una clave nueva en `IFileStorage` (el reemplazo no pisa el anterior) y se valida por contenido con `UploadedDocumentPolicy`. `IStudyPlanRepository.FindForUpdateAsync` devuelve el plan rastreado sin navegaciones: no usar `UpdateAsync` (hace `Update()` del grafo con `Career`). `courses-grouped` suma `SortOrder`, `IsAnnual` y `WorkloadHours`. `CertificateRequest` admite comprobante de arancel opcional solo para `RegularStudent` y en `Pending` (`AttachPaymentReceipt`, migración `AddCertificatePaymentReceipt`); `POST|GET /certificates/{id}/payment-receipt` (sube el alumno dueño; lee el dueño o `IsStaff`; ajeno → 404). El archivo se guarda antes de bloquear la fila (`FOR UPDATE`) y se revalida estado y tipo con el lock. El nombre por defecto pasa a «Instituto Técnico Superior Córdoba» (`TenancyOptions`, `appsettings.json`, generador de PDF); la migración de control solo renombra si el nombre era exactamente el anterior. Turno tarde: el backend lo sigue aceptando (datos conservados); solo el frontend deja de ofrecerlo. Verificado: Domain 270/270, Application 168/168 (10 nuevos), ArchUnitNET 8/8 y prueba contra PostgreSQL local: migraciones al arrancar, archivo del plan por rol (admin 200, profesor 403, sin sesión 401, archivo falso 400, otra carrera 404), comprobante (dueño 200, profesor 403/404, otro tipo 409, admin descarga el mismo archivo) y PDF emitido con «INSTITUTO TÉCNICO SUPERIOR CÓRDOBA».

- **2026-12-15 — asistencia en paralelo y filtro por carrera:** `UnitOfWork` reintenta la transacción completa (hasta 3 intentos, con espera corta) ante `40001`/`40P01` de PostgreSQL y ya no tapa el error con el rollback de una transacción terminada; solo reintenta la transacción externa, nunca una anidada. Toda operación pasada a `ExecuteIn*TransactionAsync` debe poder re-ejecutarse completa (releer dentro de la lambda, efectos externos después del commit). `GET /admin/users` acepta `careerId` opcional: solo alumnos con `StudentCareer` activa en esa carrera. Verificado: Domain 270/270, Application 158/158, ArchUnitNET 8/8; contra PostgreSQL local el guardado paralelo de dos días, que antes fallaba con 409, pasó 30/30 (no se volvió a producir un conflicto, así que el camino del reintento no quedó ejercitado), y el filtro por carrera devolvió solo alumnos.

- **2026-11-21 — v1.11.0, correcciones de las pruebas por rol:** migración `AddGradebookDatesAbsencesAndHealthInsurance` (solo columnas nuevas: `GradebookEvaluations.evaluation_date`, `GradeEntryRevisions.is_absent`, `health_insurance` en `Students` y `Teachers`; e inserta el requisito `ANALITICO` si `DocumentRequirements` está vacío). `UpdateGradebookEvaluationsCommandHandler` (`PUT /gradebooks/{id}/evaluations`) edita el formato en borrador: reordena en dos `SaveChanges` por el índice único (planilla, orden) y reparte pesos iguales con `GradebookPolicy.DistributeEqualWeights`; no quita instancias con notas. Ausente = `IsAbsent` con nota 0 (cuenta como desaprobada). `UpdateUserRoleUseCase` crea el `Teacher` al pasar a Profesor y rechaza pasar a Alumno sin `Student`: una cuenta con rol sin perfil veía pantallas de otro rol. `CalendarController` no usa `Forbid()` (sin esquema de autenticación lanza excepción y el mensaje técnico llegaba al usuario): usar `StatusCode(403, ...)`. Asistencia: `GET /attendance/sessions?courseSectionId=` (el frontend mandaba `divisionId` y la API espera `commissionId`, así que se mezclaban comisiones); `EnsureCanManagePosition` informa la fecha de inicio de la asignación. Nuevos: `IProfileContactRepository` (`GET/PUT /users/profile/contact`, solo columnas de contacto, sin adjuntar navegaciones), `StudentAdmissionDocumentsUseCase` + `AdmissionDocumentsController` (subida validada por contenido con `UploadedDocumentPolicy`, bandeja `GET /admin/student-documents`), `ContactFormatPolicy` (CUIL de 11 dígitos; teléfono de 10 dígitos entre área y número) aplicado en `UpdateUserUseCase`. Verificado: Domain 238/238, Application 145/145, ArchUnitNET 8/8 y prueba de punta a punta contra PostgreSQL 16 local (migración aplicada al iniciar, subida/rechazo de archivo falso/aprobación, contacto, CUIL y teléfono inválidos, planilla con ausente y edición de instancias, asistencia por comisión, cambio de rol).
- **2026-11-20 — v1.10.0, asignaciones masivas:** `AssignDivisionToStudentsHandler` (`POST /careers/{careerId}/divisions/{id}/students`, hasta 300) asigna división a varios alumnos con su plan vigente vía `IStudentManagementService.AssignAcademicAsync`. `AssignCoursesToTeacherHandler` (`POST /teachers/{id}/assignments/bulk`, hasta 50) reutiliza `CreateCourseSectionCommandHandler` y `AssignTeacherCommandHandler`: usa la comisión vacante (materia, división, año, cargo) o la crea con el cuatrimestre/anual del plan activo (`CreateCourseSectionCommand.IsAnnual`, opcional). Ambos devuelven `Assigned`/`Failed` por elemento. Ojo: `CreateCourseSectionCommandHandler` ya no asigna `Course`/`Division` sobre la entidad rastreada (EF las adjuntaba como modificadas y el siguiente `SaveChanges` del mismo request fallaba por `xmin`); usa `CourseSectionMapper.Map(section, course, division)`. Verificado: Application 133/133, Architecture 8/8 y prueba E2E local (9 materias asignadas, 8 comisiones creadas).
- **2026-11-15 — recuperación de contraseña por correo (v1.4.0):** `ForgotPasswordUseCase` ya no devuelve el token: valida email (y DNI si llega), genera un token atado a la institución (`tenant`) y a una huella de la contraseña (`pst`, `PasswordResetStamp`) y lo envía por `IEmailSender` (puerto en Application; `SesEmailSender` con AWSSDK.SimpleEmailV2 y `LogEmailSender` en Infrastructure, elegidos por `Email:Provider`). `ResetPasswordUseCase` rechaza tokens de otra institución o ya usados y cierra las sesiones del usuario. `ITokenService` cambió a `GeneratePasswordResetToken(userId, tenant, passwordStamp)` / `ReadPasswordResetToken`. API: enlace con el dominio de la institución (`Security/PasswordResetLinks`), rate limit `PasswordReset` (5 por IP cada 15 min) e `InvalidResetTokenException` mapeada a 400 (antes 500). Verificado: build sin errores, Domain 210/210, Application 106/106 (8 nuevos), ArchUnitNET 8/8 y prueba de punta a punta contra PostgreSQL local (DNI incorrecto sin correo, token rechazado en otra institución y en segundo uso, sesión previa cerrada, 429 al sexto pedido). No se ejecutó la regresión API ni se probó contra SES real.
- **2026-11-15 — v1.8.0, landing y pedidos de plataforma:** `PlatformRequest` vive en el esquema `control` (`ControlDbContext.PlatformRequests`, migración `AddPlatformRequests`). `PlatformRequestsController` (`/api/v1/platform/requests`, fuera de la resolución por tenant): `POST` público con rate limit `PlatformRequest` (5/h por IP) y campo trampa `Website`, que descarta el pedido respondiendo igual; `GET`/`PATCH` con `[PlatformAdminKey]`. Aprobar exige que la institución ya exista (`TenantSlug`). Aviso por `IEmailSender` a `Platform:NotifyEmail` (si no está configurado, el pedido igual se guarda). Verificado: Application 126/126 (10 nuevos), ArchUnitNET 8/8 y punta a punta contra PostgreSQL 16 (201, bot descartado, 400 reservado, 409 subdominio tomado, 401 sin clave, aprobar 400 antes del alta y OK después).
- **2026-11-15 — v1.7.0, base compartida con esquema por institución:** todas las instituciones usan la base de `DefaultConnection`; `TenantConnectionStrings.For(schema)` solo cambia el `Search Path`. `Tenant.SchemaName` (antes `DatabaseName`): `public` para ITSC, `<slug>` (con `-` → `_`) para las demás. El catálogo (`ControlDbContext`) está en el esquema `control` de la misma base, salvo que se defina `ConnectionStrings:ControlConnection`. Usar siempre `UseSchemaNpgsql` (fija `__EFMigrationsHistory` en el esquema del contexto) y `SchemaNames.Validate`/`EnsureCreatedAsync` antes de migrar un esquema; nunca interpolar un nombre de esquema sin validarlo. No agregar `HasDefaultSchema` ni esquemas explícitos al modelo del monolito: rompería el aislamiento por `search_path`. Program.cs ya no ejecuta `EnsureDeletedAsync` ante `DuplicateTable`: con la base compartida borraría todas las instituciones. Finance no cambia y solo atiende a la institución por defecto (`HttpFinanceClient`). Verificado: Domain 227/227, Application 116/116, ArchUnitNET 8/8, DevTools compila, y actualización de punta a punta contra PostgreSQL 16 (main v1.6.0 con seeds → versión nueva: `control` creado, ITSC intacto en `public`; alta de `usb` con 60 tablas; mismo email/DNI en dos instituciones sin cruces; 401 cruzados; reinicio sin errores).
- **2026-11-15 — v1.6.0, aspirantes y alta controlada:** `User` tiene `RegistrationStatus` (Approved=0 por defecto, Pending=1), `ApprovedAt` y `ApprovedByUserId`; la migración pone DEFAULT 0, así que los usuarios existentes y los seeds quedan aprobados. `RegisterUseCase.ExecutePublicAsync` (solo el endpoint público) crea la cuenta pendiente; si el email coincide exacto con `Tenant.TeacherEmailDomain` (`Domain/Services/TeacherEmailDomains`) crea un Profesor con `Teacher` inactivo y sin carrera. `ExecuteAsync` (DevTools) sigue creando alumnos aprobados. `LoginUseCase` lanza `PendingApprovalException` (403) después de verificar la contraseña. `GetAllAsync` (Gestión de Usuarios) excluye pendientes. `ApproveApplicantsUseCase` aprueba solo pendientes (máx. 500) y activa el perfil docente. El dominio docente de la institución por defecto sale de `Tenancy:DefaultTeacherEmailDomain` solo si no tiene uno. Verificado: Domain 222/222, Application 116/116, ArchUnitNET 8/8, DevTools compila, y prueba de punta a punta contra PostgreSQL 16 (migraciones, seeds aprobados, registro de alumno y docente pendientes, 400 sin carrera, 403 al iniciar sesión, listado y filtro, alta en masa con un id inexistente, perfil docente inactivo → activo, 401/403 para no Admin).
- **2026-11-15 — v1.4.1, SES en producción:** probado contra SES real en sandbox. El rol de la instancia (`infra/modules/app/iam.tf`) necesita `ses:SendEmail` sobre `identity/*` de la cuenta y región, no solo sobre el dominio remitente: en sandbox SES también autoriza contra la identidad del destinatario. `SesEmailSender` captura el *AccessDenied* y la respuesta al usuario no cambia (a propósito), así que un fallo de envío solo se ve en Loki (`email_send_failed`) o en la métrica `AWS/SES Send`.

- **2026-11-14 — multitenant (rama `feat/multitenant`):** base por institución, base de control, resolución por dominio, alta por API/pantalla `/platform`, archivos y certificados por institución. Verificado: build, Domain 209/209, Application 98/98, ArchUnitNET 8/8, modelo EF sin cambios en `AppDbContext`, y prueba manual contra PostgreSQL: alta de `ucv`, login aislado entre instituciones, CORS dinámico, 401/404/409/400 de la API de plataforma, capturas del login. No se ejecutó la regresión API ni se probó S3/Finance.

- **2026-11-14 — almacenamiento en S3 (v1.2.0):** se agregó `S3FileStorage` (AWSSDK.S3 4.1.0) en Infrastructure del monolito y de Finance, y `FileStorageRegistration.AddFileStorage` elige el adaptador por `Storage:Provider`; la clave lógica devuelta y guardada en la base no cambia y la validación rechaza segmentos vacíos, `.` y `..`. Sin cambios de esquema, contratos ni casos de uso. Verificado: build del monolito y de Finance sin errores, Domain 172/172, Application 93/93, ArchUnitNET 8/8 y prueba contra un S3 compatible local (S3Mock): guardar, leer, inexistente → null, rechazo de `..`, prefijo aplicado y fallback a disco sin configuración. No se ejecutó la regresión API ni se probó contra AWS.

- **2026-11-14 — observabilidad (v1.1.0):** todo vive en `API/Observability/`. Fuera de Development la API y Finance escriben logs JSON. `Observability__MinimumLevel=Error` (producción) sube el nivel de todas las categorías sin recompilar; `AuditLog` es una categoría propia que queda en Information (login exitoso/fallido y logout, sin email) salvo `Observability__AuditEnabled=false`. `RequestLoggingMiddleware` (primero del pipeline) registra cada request con nivel por estado (5xx Error) y alimenta `login_failed`/`logout`. `ExceptionMiddleware` registra Error sólo para 5xx; las excepciones de negocio van a Information. `POST /api/v1/client-errors` (anónimo, rate limit `ClientErrors` por IP, 16 KB) registra errores del frontend como Error. Swagger/Scalar se apagan con `Swagger__Enabled=false` (producción); por defecto siguen activos. Forwarded headers sólo con `ReverseProxy__TrustForwardedHeaders=true`. Sin cambios de esquema ni de contratos existentes (endpoint nuevo aditivo). Verificado: build sin errores, Domain 172/172, Application 93/93, ArchUnitNET 8/8 (se corrigió un ciclo Middleware↔Observability moviendo el middleware) y prueba manual en modo Production contra PostgreSQL local: con nivel Error sólo se emiten `login_failed`, `login_success`, `logout` y `client_error`, y Swagger responde 404. No se ejecutó la regresión API.

- **2026-08-24 — guía funcional M4–M11:** se consolidaron funcionalidades, actores, casos de uso, estados, API disponible, pantallas sugeridas, circuitos integrados y criterios de aceptación para frontend. El relevamiento Angular deja explícita la integración parcial de M8, el placeholder M5 y la brecha de los demás módulos. Se verificaron formato, enlaces y `git diff --check`; no se modificó código ni se reejecutaron suites para este cambio documental.
- **2026-08-24 — cierre MVP M11 recibos:** se agregó emisión automática vinculada al pago, correlativo global serializado, snapshot inmutable, PDF/SHA-256 reintentable, historial/descarga Admin o propietario, campos fiscales opcionales, volumen durable y backup coordinado. La migración es `AddDigitalReceipts`; pasaron 291/291 unit tests, build Release, ArchUnitNET 8/8, modelo EF, typecheck, migración/backfill M1–M11, M11 1/1 y regresión 34/34. Swagger confirmó 196 operaciones y Allure fue generado. M4–M11 quedan cerrados y el roadmap continúa en estabilización/release.
- **2026-08-24 — cierre MVP M10 pagos:** se agregaron cuatro medios, borradores por DNI, imputación parcial/multiconcepto, confirmación idempotente, conciliación manual de transferencias, locks serializables, reversión compensatoria e historial aislado. La migración es `AddPaymentsAndReconciliation`; pasaron 278/278 unit tests, build Release, ArchUnitNET 8/8, modelo EF, typecheck, migración/backfill M1–M10, M10 1/1 y regresión 33/33. Swagger confirmó 191 operaciones y Allure fue generado. M10 queda cerrado y el roadmap continúa en M11.
- **2026-08-24 — cierre MVP M9 cobros y conceptos:** se agregaron configuración financiera, planes/cuotas, cálculo ARS con recargo y mejor beneficio, deuda/snapshot inmutables, generación masiva idempotente con orden fijo de locks y consultas aisladas. La migración es `AddFinanceConceptsPlansAndDebts`; pasaron 256/256 unit tests, build Release, ArchUnitNET 8/8, modelo EF, typecheck, migración/backfill M1–M9, M9 1/1 y regresión 32/32. Swagger confirmó 184 operaciones y Allure fue generado. M9 queda cerrado y el roadmap continúa en M10.
- **2026-08-22 — cierre MVP M8 certificados:** se agregaron siete tipos normalizados, elegibilidad por carrera, revisión Admin, correlativo global con orden de locks concurrente, snapshot inmutable, PDF/SHA-256 reintentable, historial y descarga Admin/propietario; el filtro público conserva sólo `Pending/Approved/Rejected`. La migración es `AddCertificateIssuanceModule`; pasaron 236/236 unit tests, migración/backfill M1–M8, modelo EF sin cambios pendientes, build Release, ArchUnitNET 8/8, M8 1/1 y regresión 31/31. Swagger queda en 171 operaciones, 142 con aserción directa. M8 queda cerrado y el roadmap continúa en M9.
- **2026-08-22 — cierre MVP M7 calificaciones y mesas:** se agregaron planillas ponderadas con revisiones append-only, workflow docente–Secretaría, publicación/cierre académico, mesas con tribunal, inscripción regularizada, llamados automáticos, actas versionadas y rectificación compensatoria. La migración es `AddGradebooksAndExamTables`; pasaron 210/210 unit tests, migración M1–M7, modelo EF sin cambios pendientes, ArchUnitNET 8/8, M7 1/1 y regresión 30/30. Swagger queda en 165 operaciones, 133 con aserción directa. M7 queda cerrado y el roadmap continúa en M8.
- **2026-08-22 — cierre MVP M6 asistencias:** se agregaron sesiones por hora/día, roster por comisión, carga masiva idempotente, cálculo ponderado y riesgo, justificaciones Admin append-only, cierre/ventana de 48 horas, reapertura auditada, consultas aisladas y exportación CSV/PDF. La migración es `AddAttendanceModule`; pasaron 192/192 unit tests, migración completa, modelo EF sin cambios pendientes, ArchUnitNET 8/8, M6 1/1 y regresión 29/29. Swagger queda en 146 operaciones, 114 con aserción directa. M6 queda cerrado y el roadmap continúa en M7.
- **2026-08-22 — cierre MVP M5 cargos y asignaciones:** `TeachingPosition` incorpora comisión, ciclo, vacante y baja lógica; `TeacherAssignment` conserva designaciones append-only y sincroniza el docente vigente bajo transacción serializable. Se agregaron nueve operaciones Admin/Profesor, aislamiento de `/teachers/me/assignments` y backfill de cargos heredados. La migración pendiente consolidada es `AddTeacherDocumentsPositionsAndAssignments`; pasaron 176/176 unit tests, migración/backfill, ArchUnitNET 8/8, M5 3/3 y regresión 28/28. Swagger queda en 136 operaciones, 104 con aserción directa. M5 queda cerrado y el roadmap continúa en M6.
- **2026-08-22 — M5 documentación docente versionada:** se agregaron alta, listado y revisión Admin de documentos separados del dominio estudiantil, con formatos/tamaños controlados, auditoría y expiración de versiones anteriores bajo transacción serializable. El esquema documental se consolidó luego en la migración final M5; en este corte pasaron 166/166 unit tests, migración/backfill, ArchUnitNET 8/8, M5 2/2 y regresión 27/27. Swagger quedó en 127 operaciones, 95 con aserción directa.
- **2026-08-22 — M5 legajo docente y baja lógica:** se agregó CRUD Admin de docentes, vínculo único a usuarios Profesor, domicilio/emergencia y baja lógica idempotente auditada. La migración `AddTeacherProfilesAndSoftDelete` preserva columnas heredadas y refuerza `UserId` único; pasaron 157/157 unit tests, migración/backfill, ArchUnitNET 8/8, M5 1/1 y regresión 26/26. Swagger queda en 124 operaciones, 92 con aserción directa.
- **2026-08-22 — cierre MVP M4 antiabuso:** el alta pública incorpora rate limiting por IP con 429/`Retry-After` y challenge configurable `Disabled`/`StaticToken`/Turnstile, validado antes de persistencia y con configuración fail-fast. Pasaron 147/147 unit tests, migración/backfill, ArchUnitNET 8/8, M4 7/7 y regresión 25/25. M4 queda cerrado y el roadmap continúa en M5.
- **2026-08-22 — M4 permisos y cupos de EnrollmentPeriods:** las nueve operaciones administrativas exigen Admin con cobertura 401/403; la inscripción y actualización de cupos bloquean el período y serializan el conteo por turno para impedir sobreventa o reducción bajo ocupación. Pasaron 146/146 unit tests, migración/backfill, ArchUnitNET 8/8, M4 7/7 y regresión 25/25. Swagger permanece en 119 operaciones, 87 con aserción directa.
- **2026-08-22 — M4 acuerdos PDF y outbox durable:** confirmar una postulación persiste atómicamente un snapshot inmutable y un mensaje deduplicado; un procesador Admin reintentable genera el PDF, valida SHA-256, guarda por clave lógica y emite una notificación local idempotente fuera de la transacción. La migración es `AddAdmissionAgreementsAndOutbox`; pasaron 135/135 unit tests, migración/backfill, ArchUnitNET 8/8, M4 6/6 y regresión 24/24. Swagger queda en 119 operaciones, 80 con aserción directa.
- **2026-08-22 — M4 correlativas y documentación de admisión:** el alta de inscripción aplica el plan vigente y correlativas estrictas; las postulaciones incorporan documentos versionados y revisión Admin, y `Confirmed` exige todos los requisitos vigentes aprobados. La migración es `AddAdmissionApplicationDocuments`; pasaron 129/129 unit tests, migración/backfill, ArchUnitNET 8/8, M4 6/6 y regresión 24/24. Swagger queda en 116 operaciones, 77 con aserción directa.
- **2026-08-22 — M4 rematriculación:** se agregó renovación Admin al ciclo lectivo inmediato siguiente con validación de estudiante, membresía, plan y comisión, reemplazo transaccional de la asignación vigente e historial append-only único por carrera/ciclo. La migración es `AddStudentRematriculations`; pasaron 114/114 unit tests, migración/backfill, ArchUnitNET 8/8, M4 6/6 y regresión 24/24. Swagger queda en 113 operaciones, 73 con aserción directa.
- **2026-08-22 — M4 cupo por comisión/turno:** el formulario puede dirigirse a una comisión activa compatible; ese destino exige y conserva capacidad explícita y es único para preservar un solo pool, mientras `CommissionId = null` mantiene compatibilidad legacy. La migración es `LinkAdmissionFormsToCommissions`; pasaron 100/100 unit tests, migración/backfill, ArchUnitNET 8/8, M4 5/5 y regresión 23/23. Swagger permanece en 112 operaciones, 72 con aserción directa.
- **2026-08-22 — M4 cupo y espera FIFO:** se agregó capacidad opcional por formulario, asignación serializable con lock por formulario, espera sin reserva, expiración y promoción FIFO auditada, más configuración y barrido Admin. La migración es `AddAdmissionCapacityAndWaitlist`; pasaron 92/92 unit tests, ArchUnitNET 8/8, M4 4/4 y regresión 22/22. Swagger queda en 112 operaciones, 72 con aserción directa.
- **2026-08-22 — M4 administración de admisiones:** se agregaron seis endpoints Admin para formularios y solicitudes, filtros, transiciones validadas, concurrencia optimista e historial append-only con actor/motivo y backfill. La migración es `AddAdmissionApplicationStatusHistory`; pasaron 75/75 unit tests, ArchUnitNET 8/8, M4 3/3 y regresión total 21/21. Swagger queda en 110 operaciones, 70 con aserción directa.
- **2026-08-22 — M4 admisión pública:** se agregaron formulario configurable por `slug`, solicitud pública `PreEnrolled`, términos, reserva de 72 horas configurable, unicidad concurrente por email/DNI y la migración `AddAdmissionFormsAndApplications`. Pasaron 52/52 unit tests, migración/backfill, API M4 y regresión completa 20/20; se inventariaron las 104 operaciones Swagger en la matriz endpoint–permiso–test.
- **2026-08-22 — inicio de Etapa 0:** se agregaron 37 unit tests (29 Domain y 8 Application), el check CI `Unit Tests` y un baseline Docker E2E reproducible. Pasaron Unit Tests 37/37, migración/backfill, API Regression 19/19, generación Allure y ArchUnitNET 8/8; se corrigió el empaquetado Docker para aislar artefactos del host.
- **2026-08-22 — reporte de calidad:** se documentó la matriz AGENTS/CLAUDE → unitarios → API Regression → ArchUnitNET, incluyendo herramientas, cobertura, evidencia y brechas. Se verificaron enlaces, formato y `git diff --check`; no se reejecutaron suites para este cambio documental.
- **2026-08-22 — gate ArchUnitNET:** se agregó un proyecto xUnit v3 con 8 reglas de dependencias, controllers y ciclos, más el workflow independiente `Backend Architecture`; suite Debug 8/8 y builds Debug/Release verificados.
- **2026-08-22 — controles anti-deriva:** se formalizaron responsabilidades por capa, vertical slice canónica, límites transaccionales, contratos HTTP, excepciones heredadas y checklist de validación arquitectónica.
- **2026-08-22 — roadmap M4–M11:** se documentaron diagnóstico, etapas, contratos previstos, estrategia de automatización y criterios de cierre. M1–M3 quedan como baseline funcional y el trabajo continúa desde M4.
- **2026-08-22 — documentación operativa:** se relevó el backend y se creó este archivo. Builds Debug/Release y typecheck verificados; no se ejecutó la regresión Docker.
- **2026-08-01 — regresión API:** se agregó la suite Playwright/TypeScript/Zod/Allure, entornos Docker E2E, validación de migración/backfill y flujos P0/P1.
- **2026-08-01 — estudiantes multi-carrera:** se incorporó `StudentCareer`, relaciones por membresía, altas atómicas y la migración `AddStudentCareersAndAtomicity`.
- **2026-07-27/28 — módulo 3:** estado e historial estudiantil, comisiones, asignaciones, documentos, becas, campos personalizados y columnas de perfil faltantes.
- **2026-07-02 — académico:** períodos de inscripción, cupos, anualidad de materias y eventos de calendario.

## Mantenimiento obligatorio de este archivo

Al finalizar cualquier tarea que cambie el backend, actualizar este `AGENTS.md` en el mismo cambio:

1. Cambiar la fecha de `Estado actual`.
2. Ajustar arquitectura, módulos, migración más reciente, comandos o riesgos si dejaron de ser ciertos.
3. Agregar una entrada breve al inicio de `Últimos cambios relevantes` con fecha, resultado y verificaciones ejecutadas.
4. Conservar sólo las entradas que aporten contexto vigente; resumir o eliminar historial obsoleto para que el archivo siga siendo corto y útil.
5. No afirmar que una prueba pasó si no se ejecutó en esa tarea; diferenciar claramente evidencia actual de resultados históricos.
6. Actualizar reglas o excepciones arquitectónicas si una decisión aprobada cambia los límites de capas; nunca normalizar una desviación sin documentarla.
