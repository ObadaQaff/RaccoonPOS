# AGENTS.md

## Scope
These instructions apply to the repository rooted at `C:\Users\obadaqafisheh\source\repos\ROCCOPOS`.

## Project Location (مكان المشروع)
- The user opens, builds and runs ROCCOPOS on Windows from `C:\Users\obadaqafisheh\source\repos\ROCCOPOS`. Never use or mention `Z:` for this project; building from `Z:` was abandoned.
- An assistant running on the Mac edits `~/source/repos/ROCCOPOS` (git lives there) and, after every applied change, sends it to `C:` with `python3 ~/roccopos-sync-to-vm.py` (`--dry` first to review the list). A change is not done until the sync reports all files verified.
- The sync is one-way (Mac to `C:`) and overwrites edits made directly in Visual Studio. If the user says they edited on `C:`, bring that edit to the Mac copy first.

## Workflow Rules
- قبل استخدام أي أداة، اذكر اسمها وسبب استخدامها، وانتظر موافقتي. استخدم أقل عدد من الأدوات والاستدعاءات اللازمة للمهمة.
- لا تشغّل Build للتحقق الروتيني بعد التعديلات. أنا أشغّله، وإذا ظهر خطأ أرسله لك. شغّل Build فقط بطلب صريح مني.
- احصر الاختبار بالجزء الذي تغيّر، واستأذن قبل تشغيله.
- بعد أي تعديل، لا تشغّل Build أو Clean أو Publish، ولا تُنشئ EXE أو Installer أو أي نسخة جديدة، ولا تُشغّل اختبارات أو فحوص Build/Code، ولا تتصل بقاعدة البيانات أو تنفّذ عليها أي أمر، إلا بطلب صريح مني أو بعد إذني. المسموح دون إذن هو مراجعة الكود المعدّل بصريًا للتأكد من عدم وجود خطأ واضح فقط.
- Before making any change, show a preview first.
- List all files that will be created, edited, moved, or deleted.
- List the commands that will be run.
- Wait for my approval before making changes.

## POS Task Scope and Verification
- For Point of Sale (POS) tasks, inspect and read only the files directly related to the requested task. Do not scan or read the entire repository by default.
- Expand to additional files or projects only when the related implementation, dependency, contract, or error clearly requires it.
- Before making a POS change, identify the smallest relevant file set and avoid unrelated repository exploration to reduce time and token usage.
- After completing any task, never run Build, Clean, Publish, packaging, compilation checks, code-quality checks, or any other build-related command unless I explicitly request it.
- Do not create or regenerate EXE files, installers, publish outputs, build artifacts, check files, or any other generated build files unless I explicitly request it.
- Do not use QA tools, QA skills, automated tests, UI tests, integration tests, or test runners unless I explicitly request them. The QA sections below are reference guidance only and do not authorize execution.
- Without explicit permission, verification is limited to a focused visual review of the changed code and its immediate references for obvious errors that could prevent building. This is not a substitute for a build; I will run the build myself.
- Do not connect to, inspect, modify, or execute commands against any database during a task unless I explicitly request it.
- Keep tool calls, file reads, and command output minimal and directly related to the requested task.

## Command Conventions
- If the user message starts with `/p`, enter planning behavior.
- In `/p` mode, do not edit files yet.
- In `/p` mode, provide a technical plan, assumptions, risks, and recommended approach.
- In `/p` mode, answer technical questions in depth when needed.
- Wait for user approval before making code or file changes.

## Safety Rules
- Do not use destructive commands unless I explicitly approve them.
- Do not modify unrelated files.

## SQL Delivery
- When a database update script is requested, paste the complete SQL directly in the chat for copy/paste.
- Do not provide only a file path or file link.
- SQL scripts may also be saved in the repository, but the chat response must contain the full script.
- Never execute production SQL automatically.

## Response Style
- Keep responses concise.
- Explain what changed after the work is done.

## Repository Shape
- Main solution: `RaccoonWarehouse-master/RaccoonWarehouse.sln`
- Main desktop app: `RaccoonWarehouse-master/RaccoonWarehouse.csproj`
- Supporting projects:
  - `RaccoonWarehouse.Application`
  - `RaccoonWarehouse.Core`
  - `RaccoonWarehouse.Data`
  - `RaccoonWarehouse.Domain`

## Architecture
- This is a .NET 8 WPF desktop application.
- `RaccoonWarehouse-master` contains WPF windows, XAML, startup wiring, navigation, reports, and feature folders such as `Invoices`, `Products`, `Stocks`, `Reports`, `Auth`, and `FinancialTransactions`.
- `RaccoonWarehouse.Application` contains service-layer logic.
- `RaccoonWarehouse.Data` contains EF Core `ApplicationDbContext`, repositories, and migrations.
- `RaccoonWarehouse.Domain` contains entities and DTOs.
- `RaccoonWarehouse.Core` contains shared interfaces and common abstractions.

## Working Rules
- Start from the solution in `RaccoonWarehouse-master`, not from an individual project unless the task is isolated.
- Preserve the current layering:
  - UI/WPF code stays in `RaccoonWarehouse-master`
  - business logic goes in `RaccoonWarehouse.Application`
  - persistence changes go in `RaccoonWarehouse.Data`
  - entities/DTOs belong in `RaccoonWarehouse.Domain`
  - interfaces/shared contracts belong in `RaccoonWarehouse.Core`
- Follow existing dependency-injection registration in `RaccoonWarehouse-master/App.xaml.cs` when adding services or windows.
- Prefer extending existing feature folders instead of creating new top-level folders.
- Keep changes narrow and consistent with the existing style, even where the codebase is not perfectly clean.

## Build and Verification
- Preferred solution build:
  - `dotnet build RaccoonWarehouse-master/RaccoonWarehouse.sln`
- Preferred app build:
  - `dotnet build RaccoonWarehouse-master/RaccoonWarehouse.csproj`
- For requests to export, build, or publish an `.exe` for delivery, always rebuild from the latest current source code first and produce a fresh publish output before sharing the executable path.
- For requests to sync, update, or recreate the installer/setup executable, always rebuild from the latest current source code first, publish a fresh output, then regenerate `publish\installer\ROCCOPOS-Setup.exe` from the new publish output.
- Do not rely on older files already present in `bin`, `obj`, or prior `publish` folders when fulfilling `.exe` export requests.
- After publishing an `.exe`, report the exact output path of the newly generated file.
- After recreating the installer/setup executable, report the exact output path of the newly generated setup file.
- If a task changes EF Core models or persistence, also inspect `RaccoonWarehouse.Data/Migrations`.
- There do not appear to be dedicated test projects in this repository, so verification will often be build-focused unless tests are added later.

## QA Summary Workflow
- Before starting any new testing or QA-related update, read:
  - `RaccoonWarehouse.Tests/QA_Testing_Summary.md`
- After finishing testing or QA-related updates, update the same summary file with:
  - scope tested
  - pass/fail counts
  - key findings
  - remaining risks/gaps

## QA Testing Roles
- Act as QA when requested and translate scenarios into test cases with:
  - preconditions
  - test steps
  - expected result
  - actual result
  - pass/fail status
- Prioritize CRUD and regression coverage for critical modules (`Products`, `Invoices`, `Stocks`, `POS`).
- Prefer automated tests when feasible:
  - unit tests for service/business logic in `RaccoonWarehouse.Application`
  - integration tests for EF/repository behavior in `RaccoonWarehouse.Data`
  - UI automation tests for key WPF flows when explicitly requested
- For each bug found, provide a reproducible bug report with:
  - title
  - severity (`Critical`, `High`, `Medium`, `Low`)
  - environment/build used
  - exact reproduction steps
  - expected vs actual
  - evidence (logs/test output)
- Always provide a final QA summary:
  - tested scenarios
  - passed/failed counts
  - blocked items
  - risks and recommended next checks
- For each test execution, always do the following:
  - handle `try/catch`
  - handle program crashing and avoid it
  - add loading window where needed
  - input incorrect values and data types

## Data and Environment Notes
- `RaccoonWarehouse.Data/ApplicationDbContext.cs` currently contains a hardcoded SQL Server connection in `OnConfiguring`.
- Treat database-related edits as high risk. Do not silently replace or remove connection behavior without confirming the intended deployment setup.
- `ApplicationDbContextFactory` is present for design-time EF operations.

## UI Notes
- The app uses DI to resolve windows and services on startup.
- Many screens are code-behind heavy WPF windows rather than MVVM-first components. Match the local pattern unless the task explicitly asks for a broader refactor.
- Reports and PDF generation use libraries already referenced in the main app project, including QuestPDF, MigraDocCore, and PdfSharpCore.

## Localization Rules
- The app now supports Arabic and English localization.
- Any new feature, window, dialog, report, or UI change must support localization.
- Do not add new user-visible text in only one language.
- New labels, buttons, titles, table headers, menu items, and message boxes must be compatible with the shared localization/translation flow already used in the repo.
- When adding new visible text, also add the corresponding translation entry to the shared localization store.
- New dynamic UI actions must not depend on translated display text for logic or routing. Use stable keys such as `Tag`, enums, or internal identifiers.
- Language switching must continue to work for any new or updated UI.

## Change Guidance
- For bug fixes, inspect both the WPF window and the corresponding application service before editing.
- For new CRUD features, mirror the existing pattern:
  - domain entity/DTO updates
  - data/repository adjustments if needed
  - application service changes
  - WPF window/XAML integration
  - DI registration in `App.xaml.cs` if adding a new window or service
- For POS, invoice, stock, and report work, check for existing related feature files before introducing new flows.
- UI nullability rule:
  - If a field is nullable in entity/DTO (`?`), the UI must allow null/empty input for that field.
  - Only non-nullable fields should be treated as required in UI validation.

## Database Update Scripts
- **Mandatory, in the same task:** any task that changes the database (new table, column, index, constraint, seed/AppSettings rows) must add its script to `$Steps` in `RaccoonWarehouse-master/DatabaseScripts/Update-RoccoposDatabase.ps1` before the task is reported as done. The preview lists that file among the edited files, and the final report reminds the user to regenerate the SSMS file with `-ExportSsms`.
- Every schema change ships as a re-runnable script (`*_DATABASE_UPDATE.sql` in the repo root): guard every CREATE/ALTER with `OBJECT_ID` / `COL_LENGTH` / `sys.indexes` checks, use `SET XACT_ABORT ON` + a transaction, and THROW with a clear message when a required table is missing.
- The full ordered list lives in `RaccoonWarehouse-master/DatabaseScripts/Update-RoccoposDatabase.ps1` (`$Steps`). When adding a new update script, add it to `$Steps` in dependency order (normally at the end).
- After any change to `$Steps` or to a listed script, regenerate `RaccoonWarehouse-master/DatabaseScripts/ROCCOPOS-Full-Update-SSMS.sql` with `.\Update-RoccoposDatabase.ps1 -ExportSsms` (run from that folder). Never edit that file by hand.
- New EF migrations not yet in `ROCCOPOS-Database-Setup.sql` get a guarded script that also inserts the `__EFMigrationsHistory` row (see `EF_20261217_GOALS_TASKS_DATABASE_UPDATE.sql`).
- Scripts in SQLCMD-mode files must not contain `$(` or lines starting with `:` or `!!`.
- Not part of the update chain: `RemoveLegacy*` (destructive), demo/seed/export/reset scripts, `SPIDER_PHARMACY_PURCHASES_DATABASE_UPDATE.sql` (covered by EF), `POS_SEARCH_STAGE1_INDEXES.sql` (targets tables not in this schema).

## Permissions Rule (الصلاحيات)
- أي شاشة أو زر أو عملية أو تقرير جديد يُربط بالصلاحيات في نفس التعديل. لا تُعتبر المهمة منتهية بدون ذلك، ومعاينة أي تعديل تذكر لكل إجراء: المنطقة (Area) + العملية (Operation).
- Checklist for every new feature:
  1. Area: reuse an area in `PermissionAreaRegistry`, or add a child area listed right after its parent. Reports: key ends with `Reports` or sits under `...Reports.` so they get View/Print/Export only.
  2. Dashboard action: map it in `PermissionAreaRegistry.AreaForAction`; set its level in `PermissionActionResolver` (View for read-only screens, otherwise the default Manage).
  3. Window: inject `IPermissionService`; hide buttons with `Can(area, op)`; first line of every handler re-checks and shows the standard warning. Loaded document = Edit, new = Create; Print/Export/Delete/Post each checked separately.
  4. Service guard (`PermissionGuard.Allows`, optional `IPermissionService? permissions = null` ctor param) only when the service is not shared with POS or other screens.
  5. Help text for every new area in `PermissionHelpRegistry`; update `PermissionTemplateRegistry` when a template role needs it.
  6. Use `using PermissionOperation = RaccoonWarehouse.Domain.Enums.PermissionOperation;` or the fully qualified name (avoid CS0103 / name clashes).
  7. Never read permissions from the database per screen or report: only the in-memory `IPermissionService` loaded at login.
  8. A new operation or level value needs a check on the DB constraints (`CK_PermissionGroupPermissions_Level_0_3`) and a full SQL script.

## Avoid
- Do not move projects or restructure the solution unless explicitly requested.
- Do not hardcode additional environment-specific paths or credentials.
- Do not introduce a new architectural pattern across the codebase as part of a small feature or bug fix.
