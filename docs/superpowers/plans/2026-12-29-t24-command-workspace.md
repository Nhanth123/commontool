# T24-Style Command Workspace Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Transform `CommonTool` into a T24-style command-driven multi-tab desktop workspace with a bottom-left command box, bottom-pinned right-pane tabs, SQLite database-defined commands + Command Catalog screen, and a leak-proof per-tab scoped open/close lifecycle.

**Architecture:** Internal C# screens are registered in a typed `IScreenRegistry` (explicit ViewModel + `Func<Control>` view factories, zero reflection). SQLite (`DataContext`, bootstrapped via EF Core `MigrateAsync`) stores `CommandDefinitions` (with a stored generated `NormalizedCommandText` column for safe in-app or raw SQLite edits) and `CommandHistory`. `WorkspaceTabManager` owns per-tab `AsyncServiceScope` + `CancellationTokenSource` sessions (`Opening -> Open -> Closing -> Closed`), paired with a managed `WorkspaceScreenHost` that explicitly detaches views and clears `DataContext = null` on tab switch/close and window exit.

**Tech Stack:** .NET 10 (`net10.0`), Avalonia `12.0.1` (compiled bindings), `CommunityToolkit.Mvvm` `8.4.1`, `Microsoft.Extensions.DependencyInjection` `10.0.14`, `Microsoft.EntityFrameworkCore.Sqlite` `10.0.14`, `Serilog`, `IBMMQDotnetClient` `10.0.0.0`, custom console test runner (`CommonTool.Tests`).

**Spec:** [docs/superpowers/specs/2026-12-29-t24-command-workspace-design.md](../../specs/2026-12-29-t24-command-workspace-design.md)

## Global Constraints

- Target framework `net10.0`, `<Nullable>enable</Nullable>`, `<AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>`, single-file self-contained `win-x64` publish (`PublishSingleFile=true`).
- Workspace screens must use explicit typed `Func<Control>` view factories via `IScreenRegistry` — never reflection-based `ViewLocator` lookup.
- Do not depend on global `dotnet-ef` CLI (local tool host targets .NET 8 and is unavailable on this machine); author EF Core migration + model snapshot C# files directly under `CommonTool/Database/Migrations/` and verify with `Database.MigrateAsync()`.
- No hardcoded initial command strings seeded into `CommandDefinitions` in C#; user-facing command strings live strictly in SQLite.
- Duplicate commands are allowed and always open a new independent tab session (subsequent duplicate titles suffixed `<Title> (2)`, `<Title> (3)` using lowest unused number).
- Unknown, disabled, or misconfigured commands must show clear inline feedback near the bottom-left command box and never create a tab.
- Every open tab must be backed by an isolated `AsyncServiceScope` + `CancellationTokenSource`; failed `InitializeAsync` rolls back and disposes cleanly; closing a tab or exiting `MainWindow` cancels running work, clears `DataContext`, and disposes all scoped resources.
- Never log `IbmMqOptions.Password` in Serilog output or error messages.
- All new Avalonia controls must use `DynamicResource` brushes from `App.axaml`'s `Default` (Light) and `Dark` theme dictionaries.
- All tests run with `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj` (custom `[Test]` + `Assert` harness; no external test packages).

## Review Focus

- **Raw SQLite `INSERT` with whitespace/mixed case and case-insensitive collisions:** Inserting `'  clean,desktop  '` without `NormalizedCommandText` or timestamps must populate `NormalizedCommandText = 'CLEAN,DESKTOP'` and UTC defaults, while inserting `'CLEAN,DESKTOP'` must violate the unique constraint. *(Pinned in Task 1)*
- **Idempotent migration bootstrap on a pre-existing empty SQLite file:** Running `IDatabaseInitializer.InitializeAsync()` on an empty `.db` created earlier (or running it twice consecutively) must succeed cleanly without errors. *(Pinned in Task 1)*
- **Editing a `CommandDefinition` without false self-collision vs. colliding with another row:** Updating a command's `Description`, `DisplayTitle`, `IsEnabled`, or casing must succeed, while changing `CommandText` to match a *different* row's normalized text must return a validation error instead of throwing `DbUpdateException`. *(Pinned in Task 2)*
- **Concurrent double-close, active-task cancellation, and faulted `ShutdownAsync` during single-tab close and `ShutdownAllAsync`:** Closing a tab twice concurrently or while its `ShutdownAsync` throws must still dispose the ViewModel and `AsyncServiceScope` exactly once, cancel `LifetimeToken`, and allow `ShutdownAllAsync` to finish closing all remaining tabs. *(Pinned in Task 3)*
- **MQ connection validation and secret redaction:** Missing `HostName`/`Channel`/`QueueManagerName`/`QueueName` or missing file must fail fast without opening an MQ connection, and `IbmMqOptions.Password` must never appear in returned errors or log output. *(Pinned in Task 4)*
- **Avalonia visual detachment on tab switch/close:** `WorkspaceScreenHost` must explicitly clear `Content = null` and `previousView.DataContext = null` whenever `ActiveTab` changes or clears, preventing visual-tree roots from pinning closed ViewModels. *(Pinned in Task 7)*

---

## File Structure

**Database & Migrations (`CommonTool/Database/`)**
- `Entities/CommandDefinition.cs` — EF entity for `CommandDefinitions` table
- `Entities/CommandHistoryEntry.cs` — EF entity for `CommandHistory` table
- `Configurations/CommandDefinitionConfiguration.cs` — `IEntityTypeConfiguration<CommandDefinition>` (generated column, unique index, defaults)
- `Configurations/CommandHistoryEntryConfiguration.cs` — `IEntityTypeConfiguration<CommandHistoryEntry>` (index, defaults)
- `Migrations/20261229000000_InitialCommandWorkspace.cs` & `.Designer.cs` — initial EF Core SQLite migration
- `Migrations/DataContextModelSnapshot.cs` — EF Core model snapshot matching `DataContext`
- `IDatabaseInitializer.cs` & `DatabaseInitializer.cs` — startup `MigrateAsync()` bootstrapper
- `DataContext.cs` — adds `DbSet<CommandDefinition>` and `DbSet<CommandHistoryEntry>`

**Workspace Core (`CommonTool/Workspace/`)**
- `ScreenKeys.cs` — internal C# screen key constants (`CleanDesktop`, `RemoveDeploy`, `UploadMessage`, `CommandCatalog`)
- `ScreenDescriptor.cs` — immutable metadata + `ViewModelType` + typed `Func<Control>` factory
- `IScreenRegistry.cs` & `ScreenRegistry.cs` — case-insensitive lookup & listing of registered screens
- `ScreenOpenContext.cs` — context passed into `ScreenViewModelBase.InitializeAsync`
- `ScreenViewModelBase.cs` — abstract base VM with `LifetimeToken`, `InitializeAsync`, `ShutdownAsync`, idempotent `IAsyncDisposable`/`IDisposable`
- `TabSessionState.cs` — `Opening`, `Open`, `Closing`, `Closed`
- `ScreenTabSession.cs` — per-tab session wrapper (`SessionId`, `Title`, `CommandText`, `ScreenKey`, `ViewModel`, `State`, internal scope/CTS teardown)
- `TabOpenResult.cs` — structured open outcome (`Success`, `Session`, `ErrorMessage`)
- `IWorkspaceTabManager.cs` & `WorkspaceTabManager.cs` — scoped session open/rollback, duplicate numbering, single close, `ShutdownAllAsync`

**Services & Options (`CommonTool/Options/`, `CommonTool/Services/`)**
- `Options/IbmMqOptions.cs` — bound to `IbmMq` config section (`HostName`, `Port`, `Channel`, `QueueManagerName`, `QueueName`, optional `UserId`, `Password`)
- `Services/CommandResolutionResult.cs`, `ICommandResolver.cs`, `CommandResolver.cs` — live SQLite lookup, validation, `CommandHistory` logging & recent history retrieval
- `Services/CommandCatalogRequest.cs`, `CommandCatalogResult.cs`, `ICommandCatalogService.cs`, `CommandCatalogService.cs` — CRUD + validation for `CommandDefinitions`
- `Services/MqUploadRequest.cs`, `MqUploadResult.cs`, `IMqUploadService.cs`, `MqUploadService.cs` — managed TCP IBM MQ line streaming with guaranteed `Close()`/`Disconnect()` and cancellation
- `Services/IFilePickerService.cs` & `AvaloniaFilePickerService.cs` — testable wrapper around Avalonia `StorageProvider.OpenFilePickerAsync`

**Screens & Main Window (`CommonTool/ViewModels/`, `CommonTool/Views/`)**
- `ViewModels/Screens/CleanDesktopScreenViewModel.cs` & `Views/Screens/CleanDesktopScreenView.axaml(.cs)`
- `ViewModels/Screens/RemoveDeployScreenViewModel.cs` & `Views/Screens/RemoveDeployScreenView.axaml(.cs)`
- `ViewModels/Screens/UploadMessageScreenViewModel.cs` & `Views/Screens/UploadMessageScreenView.axaml(.cs)`
- `ViewModels/Screens/CommandCatalogScreenViewModel.cs` & `Views/Screens/CommandCatalogScreenView.axaml(.cs)`
- `Views/Controls/WorkspaceScreenHost.cs` — managed `ContentControl` with explicit `DataContext = null` teardown
- `ViewModels/MainWindowViewModel.cs` — sidebar screen launchers, bottom-left command execution & history navigation, tab selection/close, shutdown delegation
- `Views/MainWindow.axaml(.cs)` — Option 2 Split-Aligned Bottom UI, safe `Closing` teardown, Enter/Up/Down command input handling
- `App.axaml` & `App.axaml.cs` — Light/Dark theme styles for bottom tabs/command box + startup DB migration
- `DependencyInjection/ServiceCollectionExtensions.cs` — full DI wiring

**Tests (`CommonTool.Tests/`)**
- `Program.cs` — add `Assert.Null` helper
- `DatabaseTests.cs` — migration, generated column, raw SQLite insert, idempotency tests
- `CommandCatalogAndResolverTests.cs` — resolver, history, catalog CRUD & collision tests
- `WorkspaceTabManagerTests.cs` — open/close, duplicates, rollback, concurrency, fault isolation, `WeakReference` GC leak tests
- `MqUploadServiceTests.cs` — validation, redaction, cancellation, file streaming tests
- `ToolScreenViewModelsTests.cs` — `CleanDesktop`, `RemoveDeploy`, `UploadMessage` screen VM tests
- `CommandCatalogScreenViewModelTests.cs` — `CommandCatalog` screen VM tests
- `MainWindowViewModelTests.cs` & `ConfigurationAndDiTests.cs` — end-to-end command dispatch, sidebar, history navigation, DI & `IbmMqOptions` tests

---

### Task 1: Database Schema, EF Core Entities, Initial Migration & Startup Initializer

**Files:**
- Create: `CommonTool/Database/Entities/CommandDefinition.cs`
- Create: `CommonTool/Database/Entities/CommandHistoryEntry.cs`
- Create: `CommonTool/Database/Configurations/CommandDefinitionConfiguration.cs`
- Create: `CommonTool/Database/Configurations/CommandHistoryEntryConfiguration.cs`
- Create: `CommonTool/Database/Migrations/20261229000000_InitialCommandWorkspace.cs`
- Create: `CommonTool/Database/Migrations/20261229000000_InitialCommandWorkspace.Designer.cs`
- Create: `CommonTool/Database/Migrations/DataContextModelSnapshot.cs`
- Create: `CommonTool/Database/IDatabaseInitializer.cs`
- Create: `CommonTool/Database/DatabaseInitializer.cs`
- Modify: `CommonTool/Database/DataContext.cs:1-19`
- Modify: `CommonTool/DependencyInjection/ServiceCollectionExtensions.cs:34-52`
- Modify: `CommonTool.Tests/Program.cs:9-37`
- Modify: `CommonTool.Tests/DatabaseTests.cs:1-57`

**Interfaces:**
- Consumes: `DataContext`, `IDbContextFactory<DataContext>`, `DatabaseFactory.CreateConnectionString(string?)`
- Produces:
  - `CommonTool.Database.Entities.CommandDefinition`: `int Id`, `string CommandText`, `string NormalizedCommandText`, `string ScreenKey`, `string? DisplayTitle`, `string? Description`, `bool IsEnabled`, `DateTime CreatedAtUtc`, `DateTime UpdatedAtUtc`
  - `CommonTool.Database.Entities.CommandHistoryEntry`: `int Id`, `string RawInput`, `string? ResolvedCommandText`, `string? ResolvedScreenKey`, `bool Succeeded`, `string? ErrorMessage`, `DateTime ExecutedAtUtc`
  - `DataContext.CommandDefinitions` (`DbSet<CommandDefinition>`), `DataContext.CommandHistory` (`DbSet<CommandHistoryEntry>`)
  - `CommonTool.Database.IDatabaseInitializer`: `Task InitializeAsync(CancellationToken cancellationToken = default)`

- [ ] **Step 1: Add `Assert.Null` in `CommonTool.Tests/Program.cs` and write failing migration/SQLite tests in `CommonTool.Tests/DatabaseTests.cs`**

Add `Assert.Null(object? value, string? message = null)` to `CommonTool.Tests/Program.cs`, and add three `[Test]` methods to `CommonTool.Tests/DatabaseTests.cs`:

```csharp
[Test]
public async Task DatabaseInitializer_AppliesMigrationIdempotently_IncludingOnPreExistingEmptyDb()
{
    // Create empty SQLite file first (simulating legacy EnsureCreatedAsync with zero tables),
    // resolve IDatabaseInitializer from DI, call InitializeAsync() twice,
    // verify both CommandDefinitions and CommandHistory tables exist and table starts empty (Count == 0).
}

[Test]
public async Task CommandDefinitions_RawSqliteInsert_ComputesNormalizedCommandTextAndEnforcesCaseInsensitiveUniqueness()
{
    // After InitializeAsync(), run raw SQL:
    // INSERT INTO CommandDefinitions (CommandText, ScreenKey) VALUES ('  clean,desktop  ', 'CleanDesktop');
    // Read back via EF DataContext: assert NormalizedCommandText == "CLEAN,DESKTOP", IsEnabled == true,
    // CreatedAtUtc != default, UpdatedAtUtc != default.
    // Then run raw SQL INSERT with ('CLEAN,DESKTOP', 'CleanDesktop') and assert SqliteException is thrown.
}

[Test]
public async Task CommandHistory_PersistsEntriesWithDefaultTimestamp()
{
    // Insert a CommandHistoryEntry via EF DataContext and read back, verifying Id > 0,
    // RawInput, Succeeded, ErrorMessage, and ExecutedAtUtc populated.
}
```

- [ ] **Step 2: Run test suite to verify new tests fail**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build FAIL (missing `IDatabaseInitializer`, `CommandDefinition`, `CommandHistoryEntry`).

- [ ] **Step 3: Create entities, EF Core configurations, migration + snapshot, and `DatabaseInitializer`**

- Create `CommandDefinition` and `CommandHistoryEntry` in `CommonTool/Database/Entities/`.
- Create `CommandDefinitionConfiguration` (`IEntityTypeConfiguration<CommandDefinition>`):
  - Table `"CommandDefinitions"`, PK `Id`.
  - `CommandText`: required, max length 128.
  - `NormalizedCommandText`: `HasComputedColumnSql("UPPER(TRIM(\"CommandText\"))", stored: true)`, max length 128, unique index `IX_CommandDefinitions_NormalizedCommandText`.
  - `ScreenKey`: required, max length 64.
  - `DisplayTitle`: max length 128.
  - `Description`: max length 500.
  - `IsEnabled`: required, `HasDefaultValue(true)`.
  - `CreatedAtUtc` and `UpdatedAtUtc`: required, `HasDefaultValueSql("strftime('%Y-%m-%dT%H:%M:%fZ','now')")`.
- Create `CommandHistoryEntryConfiguration` (`IEntityTypeConfiguration<CommandHistoryEntry>`):
  - Table `"CommandHistory"`, PK `Id`, `RawInput` (required, max 256), `ResolvedCommandText` (max 128), `ResolvedScreenKey` (max 64), `Succeeded` (required), `ErrorMessage` (max 500), `ExecutedAtUtc` (required, default SQL `strftime('%Y-%m-%dT%H:%M:%fZ','now')`, indexed `IX_CommandHistory_ExecutedAtUtc`).
- Add `DbSet<CommandDefinition> CommandDefinitions` and `DbSet<CommandHistoryEntry> CommandHistory` to `CommonTool/Database/DataContext.cs`.
- Author `CommonTool/Database/Migrations/20261229000000_InitialCommandWorkspace.cs`, `.Designer.cs` (with `[DbContext(typeof(DataContext))]` and `[Migration("20261229000000_InitialCommandWorkspace")]`), and `DataContextModelSnapshot.cs` matching the exact schema above (no seeded rows).
- Create `IDatabaseInitializer` and `DatabaseInitializer(IDbContextFactory<DataContext> contextFactory)` whose `InitializeAsync` opens a context and calls `await context.Database.MigrateAsync(cancellationToken)`.
- Register `services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>()` in `CommonTool/DependencyInjection/ServiceCollectionExtensions.cs`.

- [ ] **Step 4: Run test suite to verify all tests pass**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: PASS (all existing 15 tests + 3 new database tests, 0 failed).

- [ ] **Step 5: Commit**

```bash
git add CommonTool/Database CommonTool/DependencyInjection/ServiceCollectionExtensions.cs CommonTool.Tests/Program.cs CommonTool.Tests/DatabaseTests.cs
git commit -m "feat: add SQLite command catalog and history schema with EF migration"
```

---

### Task 2: Typed Screen Registry, Command Resolver & Command Catalog Service

**Files:**
- Create: `CommonTool/Workspace/ScreenKeys.cs`
- Create: `CommonTool/Workspace/ScreenDescriptor.cs`
- Create: `CommonTool/Workspace/IScreenRegistry.cs`
- Create: `CommonTool/Workspace/ScreenRegistry.cs`
- Create: `CommonTool/Services/CommandResolutionStatus.cs`
- Create: `CommonTool/Services/CommandResolutionResult.cs`
- Create: `CommonTool/Services/ICommandResolver.cs`
- Create: `CommonTool/Services/CommandResolver.cs`
- Create: `CommonTool/Services/CommandCatalogRequest.cs`
- Create: `CommonTool/Services/CommandCatalogResult.cs`
- Create: `CommonTool/Services/ICommandCatalogService.cs`
- Create: `CommonTool/Services/CommandCatalogService.cs`
- Create: `CommonTool.Tests/CommandCatalogAndResolverTests.cs`

**Interfaces:**
- Consumes: `IDbContextFactory<DataContext>`, `CommandDefinition`, `CommandHistoryEntry` (from Task 1)
- Produces:
  - `CommonTool.Workspace.ScreenKeys`: `const string CleanDesktop = "CleanDesktop"`, `RemoveDeploy = "RemoveDeploy"`, `UploadMessage = "UploadMessage"`, `CommandCatalog = "CommandCatalog"`
  - `CommonTool.Workspace.ScreenDescriptor(string ScreenKey, string DefaultTitle, string Description, Type ViewModelType, Func<Avalonia.Controls.Control> CreateView)`
  - `CommonTool.Workspace.IScreenRegistry`: `bool TryGet(string screenKey, out ScreenDescriptor? descriptor)`, `IReadOnlyList<ScreenDescriptor> GetAll()`
  - `CommonTool.Services.CommandResolutionStatus`: `Resolved`, `EmptyInput`, `UnknownCommand`, `DisabledCommand`, `UnregisteredScreen`
  - `CommonTool.Services.CommandResolutionResult(CommandResolutionStatus Status, string RawInput, string? CommandText, string? ScreenKey, string? DisplayTitle, string? ErrorMessage)`
  - `CommonTool.Services.ICommandResolver`:
    - `Task<CommandResolutionResult> ResolveAsync(string rawInput, CancellationToken cancellationToken = default)`
    - `Task RecordHistoryAsync(string rawInput, string? resolvedCommandText, string? resolvedScreenKey, bool succeeded, string? errorMessage, CancellationToken cancellationToken = default)`
    - `Task<IReadOnlyList<string>> GetRecentInputsAsync(int maxCount = 50, CancellationToken cancellationToken = default)`
  - `CommonTool.Services.CommandCatalogRequest(string CommandText, string ScreenKey, string? DisplayTitle, string? Description, bool IsEnabled)`
  - `CommonTool.Services.CommandCatalogResult(bool Success, string Message, CommandDefinition? Definition = null)`
  - `CommonTool.Services.ICommandCatalogService`:
    - `Task<IReadOnlyList<CommandDefinition>> GetAllAsync(CancellationToken cancellationToken = default)`
    - `Task<CommandCatalogResult> CreateAsync(CommandCatalogRequest request, CancellationToken cancellationToken = default)`
    - `Task<CommandCatalogResult> UpdateAsync(int id, CommandCatalogRequest request, CancellationToken cancellationToken = default)`
    - `Task<CommandCatalogResult> SetEnabledAsync(int id, bool isEnabled, CancellationToken cancellationToken = default)`
    - `Task<CommandCatalogResult> DeleteAsync(int id, CancellationToken cancellationToken = default)`

- [ ] **Step 1: Write failing tests in `CommonTool.Tests/CommandCatalogAndResolverTests.cs`**

Create `[Test]` methods covering:
- `ScreenRegistry_LookupIsCaseInsensitive_AndRejectsDuplicateScreenKeys`
- `CommandResolver_ValidCommand_ResolvesCaseInsensitivelyAndTrimsWhitespace` (returns `Resolved`, `DisplayTitle` falls back to `CommandText` when null)
- `CommandResolver_UnknownCommand_ReturnsUnknownStatusWithFriendlyMessage` (`ErrorMessage` contains `"Unknown command"`)
- `CommandResolver_DisabledCommand_ReturnsDisabledStatus` (`ErrorMessage` contains `"disabled"`)
- `CommandResolver_UnregisteredScreenKey_ReturnsUnregisteredStatus` (`ErrorMessage` contains `"unknown screen"`)
- `CommandResolver_EmptyInput_ReturnsEmptyInputStatus`
- `CommandResolver_RecordHistoryAndGetRecentInputs_ReturnsMostRecentFirst`
- `CommandCatalogService_CreateUpdateToggleDelete_PersistsAndValidates`
- `CommandCatalogService_UpdateOwnRowWithSameNormalizedCommand_Succeeds_WhileCollidingWithOtherRowFailsCleanly` (Review Focus: editing a row's description/casing must succeed without false self-collision; renaming to match another row's normalized command returns `Success == false` without throwing)
- `CommandCatalogService_RejectsBlankCommandTextAndUnregisteredScreenKey`

- [ ] **Step 2: Run test suite to verify new tests fail**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build FAIL (missing `ScreenRegistry`, `CommandResolver`, `CommandCatalogService`).

- [ ] **Step 3: Implement `IScreenRegistry`, `ICommandResolver`, and `ICommandCatalogService`**

- `ScreenRegistry(IEnumerable<ScreenDescriptor> descriptors)`: stores descriptors in a `Dictionary<string, ScreenDescriptor>(StringComparer.OrdinalIgnoreCase)`, throwing `InvalidOperationException` on duplicate `ScreenKey` registration, and returns `GetAll()` ordered by `ScreenKey`.
- `CommandResolver(IDbContextFactory<DataContext> dbFactory, IScreenRegistry screenRegistry)`:
  - `ResolveAsync`: trims input; if empty returns `EmptyInput`; normalizes `ToUpperInvariant()`; queries `CommandDefinitions` via `await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken)` with `AsNoTracking()` matching `NormalizedCommandText == normalized`.
  - Checks missing row -> `UnknownCommand` (`$"Unknown command '{trimmed}'."`), `!def.IsEnabled` -> `DisabledCommand` (`$"Command '{def.CommandText}' is disabled."`), `!_screenRegistry.TryGet(def.ScreenKey, out _)` -> `UnregisteredScreen` (`$"Command '{def.CommandText}' maps to unknown screen '{def.ScreenKey}'."`), else `Resolved` with `DisplayTitle = string.IsNullOrWhiteSpace(def.DisplayTitle) ? def.CommandText : def.DisplayTitle.Trim()`.
  - `RecordHistoryAsync` inserts `CommandHistoryEntry` with `DateTime.UtcNow`.
  - `GetRecentInputsAsync` returns recent distinct-consecutive or chronological `RawInput` strings ordered by `Id` descending (up to `maxCount`).
- `CommandCatalogService(IDbContextFactory<DataContext> dbFactory, IScreenRegistry screenRegistry)`:
  - Validates trimmed `CommandText` non-empty (max 128), `ScreenKey` exists in `IScreenRegistry` (storing canonical `descriptor.ScreenKey`), and checks for normalized duplicate against other rows (`x.NormalizedCommandText == normalized && x.Id != currentId`), also catching `DbUpdateException` on unique constraint races to return a clean `CommandCatalogResult(false, ...)`.
  - Sets `CreatedAtUtc` / `UpdatedAtUtc` to `DateTime.UtcNow` on create/update/toggle.

- [ ] **Step 4: Run test suite to verify all tests pass**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: PASS (all Task 1 + Task 2 tests pass, 0 failed).

- [ ] **Step 5: Commit**

```bash
git add CommonTool/Workspace CommonTool/Services CommonTool.Tests/CommandCatalogAndResolverTests.cs
git commit -m "feat: add typed screen registry, command resolver, and catalog service"
```

---

### Task 3: Scoped Tab Session Manager & Leak-Proof Open/Close Lifecycle

**Files:**
- Create: `CommonTool/Workspace/ScreenOpenContext.cs`
- Create: `CommonTool/Workspace/ScreenViewModelBase.cs`
- Create: `CommonTool/Workspace/TabSessionState.cs`
- Create: `CommonTool/Workspace/ScreenTabSession.cs`
- Create: `CommonTool/Workspace/TabOpenResult.cs`
- Create: `CommonTool/Workspace/IWorkspaceTabManager.cs`
- Create: `CommonTool/Workspace/WorkspaceTabManager.cs`
- Create: `CommonTool.Tests/WorkspaceTabManagerTests.cs`

**Interfaces:**
- Consumes: `IScreenRegistry`, `ScreenDescriptor` (from Task 2), `IServiceScopeFactory`
- Produces:
  - `CommonTool.Workspace.ScreenOpenContext(Guid SessionId, string ScreenKey, string CommandText, string Title)`
  - `CommonTool.Workspace.ScreenViewModelBase : ViewModelBase, IAsyncDisposable, IDisposable`:
    - `protected CancellationToken LifetimeToken { get; }`
    - `internal void AttachLifetimeToken(CancellationToken token)`
    - `public virtual Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)`
    - `public virtual Task ShutdownAsync()`
    - `protected virtual ValueTask DisposeAsyncCore()` / `protected virtual void DisposeManaged()`
    - `public bool IsDisposed { get; }`
  - `CommonTool.Workspace.TabSessionState`: `Opening`, `Open`, `Closing`, `Closed`
  - `CommonTool.Workspace.ScreenTabSession : ObservableObject`:
    - `Guid SessionId`, `string ScreenKey`, `string CommandText`, `string BaseTitle`, `string Title`, `ScreenDescriptor Descriptor`, `ScreenViewModelBase ViewModel`, `TabSessionState State`, `bool IsActive` (observable; maintained by `WorkspaceTabManager` whenever `ActiveTab` changes so Avalonia compiled bindings can bind `Classes.active="{Binding IsActive}"` directly)
  - `CommonTool.Workspace.TabOpenResult(bool Success, ScreenTabSession? Session, string? ErrorMessage)`
  - `CommonTool.Workspace.IWorkspaceTabManager : INotifyPropertyChanged`:
    - `ReadOnlyObservableCollection<ScreenTabSession> OpenTabs { get; }`
    - `ScreenTabSession? ActiveTab { get; set; }`
    - `Task<TabOpenResult> OpenScreenAsync(string screenKey, string commandText, string? displayTitle = null, CancellationToken cancellationToken = default)`
    - `Task CloseTabAsync(ScreenTabSession session)`
    - `Task ShutdownAllAsync()`

- [ ] **Step 1: Write failing lifecycle & memory-leak tests in `CommonTool.Tests/WorkspaceTabManagerTests.cs`**

Create `[Test]` methods using fake scoped services & test `ScreenViewModelBase` subclasses:
- `OpenScreenAsync_ValidScreen_InitializesBeforeAddingAndActivatesTab` (verifies `InitializeAsync` ran before tab appeared, `State == Open`, `ActiveTab == session`)
- `OpenScreenAsync_DuplicateCommand_OpensIndependentScopedTabsWithNumberedTitles` (opens twice -> 2 tabs with distinct scoped dependency instances, titles `"CLEAN,DESKTOP"` and `"CLEAN,DESKTOP (2)"`; closing tab 1 and opening another reuses lowest unused suffix cleanly)
- `OpenScreenAsync_UnregisteredScreen_ReturnsErrorWithoutCreatingTab`
- `OpenScreenAsync_InitializeThrows_DisposesViewModelAndScopeAndLeavesOpenTabsEmpty` (verifies zero leaked tabs or undisposed scopes on failed open)
- `CloseTabAsync_CancelsLifetimeToken_RunsShutdown_DisposesScopeAndSelectsAdjacentTab` (starts an async wait on `LifetimeToken`, closes tab, asserts token cancelled, `ShutdownAsync` completed, ViewModel + scoped service disposed, `State == Closed`, adjacent tab becomes `ActiveTab`)
- `CloseTabAsync_ConcurrentDoubleClose_AndFaultedShutdown_StillDisposesScopeExactlyOnce` (Review Focus: calling `CloseTabAsync` twice in parallel and throwing from `ShutdownAsync` still disposes ViewModel & scope exactly once without crashing)
- `ShutdownAllAsync_ClosesAllTabs_EvenWhenOneTabThrowsDuringShutdown` (Review Focus: 3 open tabs where tab 2 throws in `ShutdownAsync` -> all 3 tabs reach `Closed` and all 3 scopes are disposed)
- `CloseTabAsync_AllowsGarbageCollectionOfClosedViewModelAndScopedService` (isolated `[MethodImpl(MethodImplOptions.NoInlining)]` helper opens & closes a tab, returns `(WeakReference<TestScreenViewModel>, WeakReference<TestScopedDependency>)`; outer test runs GC loop `GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();` and asserts both `TryGetTarget` return `false`)

- [ ] **Step 2: Run test suite to verify new tests fail**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build FAIL (missing `ScreenViewModelBase`, `WorkspaceTabManager`, etc.).

- [ ] **Step 3: Implement `ScreenViewModelBase`, `ScreenTabSession`, and `WorkspaceTabManager`**

- `ScreenViewModelBase`:
  - Uses `private int _disposeState` with `Interlocked.Exchange(ref _disposeState, 1) == 0` guard so `Dispose()` and `DisposeAsync()` are strictly idempotent.
- `WorkspaceTabManager(IScreenRegistry screenRegistry, IServiceScopeFactory scopeFactory)`:
  - `OpenScreenAsync`:
    1. Lookup `ScreenDescriptor` via `_screenRegistry.TryGet(screenKey, out var descriptor)`. If missing, return failure `TabOpenResult`.
    2. Create `AsyncServiceScope` via `_scopeFactory.CreateAsyncScope()` and `CancellationTokenSource`.
    3. Resolve `ScreenViewModelBase` via `(ScreenViewModelBase)scope.ServiceProvider.GetRequiredService(descriptor.ViewModelType)` and call `AttachLifetimeToken(cts.Token)`.
    4. Compute display title (`baseTitle = displayTitle ?? descriptor.DefaultTitle`; if any open tab already has `BaseTitle == baseTitle`, pick lowest integer `n >= 2` such that `$"{baseTitle} ({n})"` is not currently used in `OpenTabs`).
    5. Run `await viewModel.InitializeAsync(context, linkedCts.Token)`.
    6. Catch any exception: log via `Serilog.Log.Error`, cancel `cts`, safely dispose `viewModel`, `scope`, `cts`, and return `new TabOpenResult(false, null, $"Failed to open '{commandText}': {ex.Message}")`.
    7. On success: mark `session.State = TabSessionState.Open`, append to `_openTabs`, set `ActiveTab = session`, return `new TabOpenResult(true, session, null)`.
  - `CloseTabAsync(ScreenTabSession session)`:
    - Atomically transition `session.TryBeginClose()` (`Open -> Closing`); if already closing/closed, return immediately.
    - Cancel `session.LifetimeCts`.
    - Capture index in `_openTabs`; if `ReferenceEquals(ActiveTab, session)`, select neighbor (`index > 0 ? _openTabs[index - 1] : (_openTabs.Count > 1 ? _openTabs[1] : null)`) **before** or immediately upon removing `session` from `_openTabs`.
    - In `try / finally`, execute `ShutdownAsync()` (catching/logging exceptions so disposal never aborts), `DisposeAsync()` on ViewModel, `DisposeAsync()` on `AsyncServiceScope`, `Dispose()` on `LifetimeCts`, and set `State = TabSessionState.Closed`.
  - `ShutdownAllAsync()`: snapshots `_openTabs.ToArray()`, clears `ActiveTab = null`, closes every session catching per-tab errors so every remaining tab is still torn down and disposed.

- [ ] **Step 4: Run test suite to verify all tests pass (including `WeakReference` GC leak test)**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: PASS (all tests including GC reclamation test pass, 0 failed).

- [ ] **Step 5: Commit**

```bash
git add CommonTool/Workspace CommonTool.Tests/WorkspaceTabManagerTests.cs
git commit -m "feat: add scoped tab session manager with leak-proof lifecycle"
```

---

### Task 4: IBM MQ Options & Upload Service

**Files:**
- Create: `CommonTool/Options/IbmMqOptions.cs`
- Create: `CommonTool/Services/MqUploadRequest.cs`
- Create: `CommonTool/Services/MqUploadResult.cs`
- Create: `CommonTool/Services/IMqUploadService.cs`
- Create: `CommonTool/Services/MqUploadService.cs`
- Modify: `CommonTool/appsettings.json:1-13`
- Modify: `CommonTool/DependencyInjection/ServiceCollectionExtensions.cs:34-52`
- Create: `CommonTool.Tests/MqUploadServiceTests.cs`

**Interfaces:**
- Consumes: `IConfiguration` (`IbmMq` section), `IBM.WMQ` (`MQC`, `MQQueueManager`, `MQQueue`, `MQMessage`, `MQPutMessageOptions`, `MQException`)
- Produces:
  - `CommonTool.Options.IbmMqOptions`: `const string SectionName = "IbmMq"`, `string HostName`, `int Port = 1414`, `string Channel`, `string QueueManagerName`, `string QueueName`, `string UserId`, `string Password`
  - `CommonTool.Services.MqUploadRequest(string FilePath, string QueueManagerName, string QueueName)`
  - `CommonTool.Services.MqUploadResult(bool Success, string Message, int SentCount = 0)`
  - `CommonTool.Services.IMqUploadService`: `Task<MqUploadResult> UploadFileAsync(MqUploadRequest request, CancellationToken cancellationToken = default)`
  - Internal seam `IMqQueueSession` / `IMqConnectionFactory` (or `internal` factory delegate) so unit tests verify line streaming, whitespace skipping, cancellation between lines, guaranteed `Close()`/`Disconnect()` on error, and auth property wiring without needing a live IBM MQ broker.

- [ ] **Step 1: Write failing tests in `CommonTool.Tests/MqUploadServiceTests.cs`**

Create `[Test]` methods covering:
- `IbmMqOptions_BindsFromConfigurationIncludingOptionalCredentials`
- `MqUploadService_ValidatesMissingConfigAndMissingFileWithoutConnecting` (blank `HostName`, `Channel`, `QueueManagerName`, `QueueName`, or nonexistent file -> returns `Success == false` and factory connect count == 0)
- `MqUploadService_StreamsNonEmptyLinesAndClosesSessionOnSuccess` (3 non-empty lines + 2 blank lines -> puts 3 messages, `SentCount == 3`, `Closed == true`, `Disconnected == true`)
- `MqUploadService_CancelsBetweenMessagesAndAlwaysClosesSession` (cancels after message 1 -> returns cancelled failure or throws `OperationCanceledException` while guaranteeing `Closed == true` and `Disconnected == true`)
- `MqUploadService_BuildConnectionProperties_SetsManagedTcpAndOptionalAuth_AndNeverLeaksPasswordInErrorMessage` (Review Focus: verifies `TRANSPORT_PROPERTY = TRANSPORT_MQSERIES_MANAGED`, `HOST_NAME_PROPERTY`, `PORT_PROPERTY`, `CHANNEL_PROPERTY`; omits `USER_ID_PROPERTY`/`PASSWORD_PROPERTY` when `UserId` is blank; includes them when `UserId` is set; asserts simulated MQ failure message never contains the secret password string)

- [ ] **Step 2: Run test suite to verify new tests fail**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build FAIL (missing `IbmMqOptions`, `MqUploadService`).

- [ ] **Step 3: Implement `IbmMqOptions`, `IMqUploadService`, and `MqUploadService`**

- Add `"UserId": ""` and `"Password": ""` to `IbmMq` section in `CommonTool/appsettings.json`.
- Create `IbmMqOptions` in `CommonTool/Options/IbmMqOptions.cs`.
- Create `MqUploadRequest`, `MqUploadResult`, `IMqUploadService`, and `MqUploadService` in `CommonTool/Services/`:
  - `internal static Hashtable BuildConnectionProperties(IbmMqOptions options)` configures `MQC.TRANSPORT_PROPERTY = MQC.TRANSPORT_MQSERIES_MANAGED`, `MQC.HOST_NAME_PROPERTY`, `MQC.PORT_PROPERTY`, `MQC.CHANNEL_PROPERTY`, plus `MQC.USER_ID_PROPERTY` and `MQC.PASSWORD_PROPERTY` only when `!string.IsNullOrWhiteSpace(options.UserId)`.
  - `UploadFileAsync` validates `HostName`, `Port > 0`, `Channel`, `request.QueueManagerName`, `request.QueueName`, and `File.Exists(request.FilePath)` before opening any MQ connection.
  - Streams lines on background `Task.Run` via `File.ReadLines(request.FilePath)`, skipping whitespace lines, calling `cancellationToken.ThrowIfCancellationRequested()` before each put, and always invoking `queue?.Close()` and `queueManager?.Disconnect()` in `finally`.
  - Never includes `Password` in any Serilog call or returned `MqUploadResult.Message`.
- Bind `services.Configure<IbmMqOptions>(configuration.GetSection(IbmMqOptions.SectionName))` and register `services.AddSingleton<IMqUploadService, MqUploadService>()` in `ServiceCollectionExtensions.cs`.

- [ ] **Step 4: Run test suite to verify all tests pass**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: PASS (all tests including `MqUploadServiceTests`, 0 failed).

- [ ] **Step 5: Commit**

```bash
git add CommonTool/Options/IbmMqOptions.cs CommonTool/Services/MqUploadRequest.cs CommonTool/Services/MqUploadResult.cs CommonTool/Services/IMqUploadService.cs CommonTool/Services/MqUploadService.cs CommonTool/appsettings.json CommonTool/DependencyInjection/ServiceCollectionExtensions.cs CommonTool.Tests/MqUploadServiceTests.cs
git commit -m "feat: add managed IBM MQ upload service and options"
```

---

### Task 5: Utility Tool Screens (`CleanDesktop`, `RemoveDeploy`, `UploadMessage`)

**Files:**
- Create: `CommonTool/Services/IFilePickerService.cs`
- Create: `CommonTool/Services/AvaloniaFilePickerService.cs`
- Create: `CommonTool/ViewModels/Screens/CleanDesktopScreenViewModel.cs`
- Create: `CommonTool/Views/Screens/CleanDesktopScreenView.axaml`
- Create: `CommonTool/Views/Screens/CleanDesktopScreenView.axaml.cs`
- Create: `CommonTool/ViewModels/Screens/RemoveDeployScreenViewModel.cs`
- Create: `CommonTool/Views/Screens/RemoveDeployScreenView.axaml`
- Create: `CommonTool/Views/Screens/RemoveDeployScreenView.axaml.cs`
- Create: `CommonTool/ViewModels/Screens/UploadMessageScreenViewModel.cs`
- Create: `CommonTool/Views/Screens/UploadMessageScreenView.axaml`
- Create: `CommonTool/Views/Screens/UploadMessageScreenView.axaml.cs`
- Create: `CommonTool.Tests/ToolScreenViewModelsTests.cs`

**Interfaces:**
- Consumes: `ScreenViewModelBase`, `ScreenOpenContext` (Task 3), `ICleanupService`, `CleanupOptions`, `IMqUploadService`, `IbmMqOptions` (Task 4)
- Produces:
  - `CommonTool.Services.IFilePickerService`: `Task<string?> PickSingleFileAsync(string title, CancellationToken cancellationToken = default)`
  - `CommonTool.ViewModels.Screens.CleanDesktopScreenViewModel : ScreenViewModelBase`: `DesktopPath`, `IsBusy`, `StatusMessage`, `RunCleanupCommand`
  - `CommonTool.ViewModels.Screens.RemoveDeployScreenViewModel : ScreenViewModelBase`: `DeployFolderPath`, `IsBusy`, `IsConfirmingDeployDelete`, `StatusMessage`, `RequestRemoveDeployFolderCommand`, `ConfirmRemoveDeployFolderCommand`, `CancelRemoveDeployFolderCommand`
  - `CommonTool.ViewModels.Screens.UploadMessageScreenViewModel : ScreenViewModelBase`: `HostDisplay`, `QueueManagerName`, `QueueName`, `FilePath`, `IsBusy`, `StatusMessage`, `BrowseFileCommand`, `UploadCommand`
  - Corresponding Avalonia `UserControl` views in `CommonTool.Views.Screens` with compiled bindings (`x:DataType`).

- [ ] **Step 1: Write failing tests in `CommonTool.Tests/ToolScreenViewModelsTests.cs`**

Create `[Test]` methods covering:
- `CleanDesktopScreenViewModel_StartsIdleWithoutCallingService_AndRunsOnCommandWithLifetimeToken` (User decision `3A`: after `InitializeAsync`, `DesktopCalls == 0`; executing `RunCleanupCommand` invokes `ICleanupService.RemoveDesktopShortcutsAsync` with the tab's `LifetimeToken`, updates `StatusMessage`, resets `IsBusy`)
- `RemoveDeployScreenViewModel_RequiresConfirmation_CancelResets_ConfirmInvokesServiceWithLifetimeToken`
- `UploadMessageScreenViewModel_PreFillsQueueSettingsFromOptions_AllowsPerTabOverride_AndUploadsSelectedFile` (User decision `2A`: verifies initial `QueueManagerName`/`QueueName` from `IbmMqOptions`, overrides per tab, picks file via fake `IFilePickerService`, invokes fake `IMqUploadService` with overridden queue values and `LifetimeToken`)
- `UploadMessageScreenViewModel_HandlesCancellationCleanlyWithoutUnhandledException` (cancelling `LifetimeToken` mid-upload resets `IsBusy` and sets cancelled status message)

- [ ] **Step 2: Run test suite to verify new tests fail**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build FAIL (missing screen ViewModels & `IFilePickerService`).

- [ ] **Step 3: Implement `IFilePickerService`, the 3 screen ViewModels, and their 3 Avalonia `UserControl` Views**

- `AvaloniaFilePickerService`: resolves active `MainWindow` dynamically at call time via `Application.Current?.ApplicationLifetime` (`IClassicDesktopStyleApplicationLifetime.MainWindow?.StorageProvider`) — never stores a strong `Window` field — and calls `OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false })`, returning `files.FirstOrDefault()?.TryGetLocalPath()`.
- `CleanDesktopScreenViewModel(ICleanupService cleanupService, IOptions<CleanupOptions> options)`: starts idle (`StatusMessage = "Ready to clean desktop .url shortcuts."`), exposes `DesktopPath = options.Value.GetEffectiveDesktopPath()`, executes `RemoveDesktopShortcutsAsync(LifetimeToken)` with `OperationCanceledException` handling in `try/catch/finally`.
- `RemoveDeployScreenViewModel(ICleanupService cleanupService, IOptions<CleanupOptions> options)`: mirrors existing confirmation UX (`RequestRemoveDeployFolderCommand`, `ConfirmRemoveDeployFolderCommand`, `CancelRemoveDeployFolderCommand`), passes `LifetimeToken`.
- `UploadMessageScreenViewModel(IMqUploadService mqUploadService, IOptions<IbmMqOptions> options, IFilePickerService filePickerService)`: pre-fills `QueueManagerName` and `QueueName` from `options.Value`, exposes read-only `HostDisplay` (`HostName:Port / Channel` — never displays password), `BrowseFileCommand`, and `UploadCommand` calling `UploadFileAsync(new MqUploadRequest(FilePath, QueueManagerName, QueueName), LifetimeToken)`.
- Build clean, theme-aware AXAML views (`CleanDesktopScreenView`, `RemoveDeployScreenView`, `UploadMessageScreenView`) using existing `App.axaml` resources (`AppCardBackgroundBrush`, `AppBorderBrush`, `AppDangerCardBackgroundBrush`, `Button.app-btn`, `Button.danger-btn`) and compiled `x:DataType` bindings.

- [ ] **Step 4: Run test suite and `dotnet build` to verify views compile and tests pass**

Run: `dotnet build CommonTool\CommonTool.csproj; dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build succeeds with 0 errors and all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add CommonTool/Services/IFilePickerService.cs CommonTool/Services/AvaloniaFilePickerService.cs CommonTool/ViewModels/Screens CommonTool/Views/Screens CommonTool.Tests/ToolScreenViewModelsTests.cs
git commit -m "feat: add CleanDesktop, RemoveDeploy, and UploadMessage tabbed screens"
```

---

### Task 6: Command Catalog Screen (`CommandCatalog`)

**Files:**
- Create: `CommonTool/ViewModels/Screens/CommandCatalogScreenViewModel.cs`
- Create: `CommonTool/Views/Screens/CommandCatalogScreenView.axaml`
- Create: `CommonTool/Views/Screens/CommandCatalogScreenView.axaml.cs`
- Create: `CommonTool.Tests/CommandCatalogScreenViewModelTests.cs`

**Interfaces:**
- Consumes: `ScreenViewModelBase`, `ScreenOpenContext` (Task 3), `ICommandCatalogService`, `CommandCatalogRequest` (Task 2), `IScreenRegistry`, `ScreenDescriptor` (Task 2), `CommandDefinition` (Task 1)
- Produces:
  - `CommonTool.ViewModels.Screens.CommandCatalogScreenViewModel : ScreenViewModelBase`:
    - `IReadOnlyList<ScreenDescriptor> AvailableScreens { get; }`
    - `ObservableCollection<CommandDefinition> Commands { get; }`
    - `CommandDefinition? SelectedCommand` (selecting populates form fields for editing)
    - Form fields: `CommandTextInput`, `SelectedScreenKey`, `DisplayTitleInput`, `DescriptionInput`, `IsEnabledInput`, `IsEditing` (`EditingId != null`)
    - `StatusMessage`, `IsError`, `IsBusy`
    - Commands: `RefreshCommand`, `NewCommandCommand`, `SaveCommand`, `ToggleEnabledCommand`, `DeleteSelectedCommand`
  - `CommonTool.Views.Screens.CommandCatalogScreenView` (`UserControl` with compiled bindings)

- [ ] **Step 1: Write failing tests in `CommonTool.Tests/CommandCatalogScreenViewModelTests.cs`**

Create `[Test]` methods covering:
- `InitializeAsync_LoadsRegisteredScreensAndExistingCommandDefinitions`
- `SaveCommand_CreatesNewCommandAndReloadsList`
- `SelectCommandAndSave_UpdatesExistingCommandWithoutSelfCollision`
- `ToggleEnabledCommand_FlipsEnabledStateInDatabase`
- `DeleteSelectedCommand_RemovesRowAndClearsSelection`
- `SaveCommand_DuplicateOrInvalidInput_SetsIsErrorTrueWithMessage`

- [ ] **Step 2: Run test suite to verify new tests fail**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build FAIL (missing `CommandCatalogScreenViewModel`).

- [ ] **Step 3: Implement `CommandCatalogScreenViewModel` and `CommandCatalogScreenView`**

- `CommandCatalogScreenViewModel(ICommandCatalogService catalogService, IScreenRegistry screenRegistry)`:
  - `InitializeAsync`: populates `AvailableScreens` from `screenRegistry.GetAll()`, sets default `SelectedScreenKey` to first available screen, and loads `Commands` via `catalogService.GetAllAsync(cancellationToken)`.
  - Selecting a `CommandDefinition` populates `EditingId`, `CommandTextInput`, `SelectedScreenKey`, `DisplayTitleInput`, `DescriptionInput`, `IsEnabledInput`.
  - `NewCommandCommand` clears selection & resets form fields for adding a new command.
  - `SaveCommand` calls `CreateAsync` (when `EditingId is null`) or `UpdateAsync` (when editing), displays returned `Message` (`IsError = !result.Success`), and refreshes `Commands` on success.
  - `ToggleEnabledCommand` and `DeleteSelectedCommand` persist via `ICommandCatalogService` and refresh `Commands`.
  - Clears `Commands` collection in `DisposeManaged()` to drop UI bindings cleanly.
- `CommandCatalogScreenView.axaml`: two-section theme-aware screen showing (1) available `ScreenKey` reference chips/list + existing `CommandDefinitions` list (`CommandText`, `ScreenKey`, `DisplayTitle`, `Enabled` badge), and (2) Add/Edit form (`Command Text`, `Screen Key` ComboBox, `Display Title`, `Description`, `Enabled` CheckBox, `New`, `Save`, `Toggle Enable`, `Delete`, `Refresh`, inline status/error banner).

- [ ] **Step 4: Run build and test suite to verify all tests pass**

Run: `dotnet build CommonTool\CommonTool.csproj; dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build succeeds with 0 errors and all tests PASS.

- [ ] **Step 5: Commit**

```bash
git add CommonTool/ViewModels/Screens/CommandCatalogScreenViewModel.cs CommonTool/Views/Screens/CommandCatalogScreenView.axaml CommonTool/Views/Screens/CommandCatalogScreenView.axaml.cs CommonTool.Tests/CommandCatalogScreenViewModelTests.cs
git commit -m "feat: add in-app Command Catalog screen for managing DB commands"
```

---

### Task 7: Split-Aligned Bottom MainWindow, Managed `WorkspaceScreenHost`, DI Wiring & Safe Shutdown

**Files:**
- Create: `CommonTool/Views/Controls/WorkspaceScreenHost.cs`
- Modify: `CommonTool/App.axaml:1-117`
- Modify: `CommonTool/App.axaml.cs:1-38`
- Modify: `CommonTool/DependencyInjection/ServiceCollectionExtensions.cs:1-53`
- Modify: `CommonTool/ViewModels/MainWindowViewModel.cs:1-101`
- Modify: `CommonTool/Views/MainWindow.axaml:1-107`
- Modify: `CommonTool/Views/MainWindow.axaml.cs:1-94`
- Modify: `CommonTool.Tests/MainWindowViewModelTests.cs:1-100`
- Modify: `CommonTool.Tests/ConfigurationAndDiTests.cs:1-82`

**Interfaces:**
- Consumes: `IDatabaseInitializer` (Task 1), `IScreenRegistry`, `ICommandResolver`, `ICommandCatalogService` (Task 2), `IWorkspaceTabManager`, `ScreenTabSession`, `ScreenKeys` (Task 3), `IMqUploadService`, `IbmMqOptions` (Task 4), all 4 Screen ViewModels & Views + `IFilePickerService` (Tasks 5–6)
- Produces:
  - `CommonTool.Views.Controls.WorkspaceScreenHost : ContentControl`:
    - Styled Avalonia property `ActiveSession` (`ScreenTabSession?`)
    - On change: explicitly sets `previousView.DataContext = null` and `Content = null`, then creates new view via `ActiveSession.Descriptor.CreateView()` and binds `view.DataContext = ActiveSession.ViewModel`
  - `CommonTool.ViewModels.MainWindowViewModel : ViewModelBase`:
    - `ReadOnlyObservableCollection<ScreenTabSession> OpenTabs`
    - `ScreenTabSession? ActiveTab`
    - `bool HasOpenTabs`
    - `string CommandInput`, `string CommandFeedbackMessage`, `bool IsCommandError`
    - `Task InitializeAsync(CancellationToken cancellationToken = default)` (loads recent `CommandHistory` inputs for Up/Down recall)
    - Commands: `OpenScreenByKeyCommand` (for sidebar buttons; opens by `ScreenKey` using `descriptor.DefaultTitle`), `ExecuteCommandCommand`, `SelectTabCommand`, `CloseTabCommand`, `HistoryUpCommand`, `HistoryDownCommand`
    - `Task ShutdownAsync()` (delegates to `IWorkspaceTabManager.ShutdownAllAsync()`)

- [ ] **Step 1: Write failing tests in `CommonTool.Tests/MainWindowViewModelTests.cs` and `CommonTool.Tests/ConfigurationAndDiTests.cs`**

Update `MainWindowViewModelTests.cs` and `ConfigurationAndDiTests.cs` with `[Test]` methods covering:
- `ExecuteCommandAsync_ValidDbCommand_OpensTabClearsInputAndLogsHistory`
- `ExecuteCommandAsync_DuplicateDbCommand_OpensSecondIndependentTab`
- `ExecuteCommandAsync_UnknownCommand_DisplaysErrorMessageAndOpensNoTab`
- `OpenScreenByKeyCommand_OpensSidebarScreenDirectlyEvenWhenDbTableIsEmpty`
- `HistoryUpAndDown_CyclesRecentCommandInputs`
- `ShutdownAsync_ClosesAndDisposesAllOpenTabs`
- `WorkspaceScreenHost_ClearsPreviousViewDataContextOnSwitchAndClose` (Review Focus: registers lightweight `() => new Avalonia.Controls.Control()` factories so no font/platform renderer is required in headless tests; sets `ActiveSession` to session 1, captures the mounted `Control`, switches to session 2 then `null`, asserts previous `Control.DataContext` is `null` and `Host.Content` is `null`)
- `AddCommonToolServices_ResolvesFullWorkspaceGraphAndAllFourRegisteredScreens` (resolves `IDatabaseInitializer`, `IScreenRegistry`, `ICommandResolver`, `ICommandCatalogService`, `IWorkspaceTabManager`, `IMqUploadService`, `IFilePickerService`, `MainWindowViewModel`, and verifies all 4 `ScreenKeys` are registered)

- [ ] **Step 2: Run test suite to verify new tests fail**

Run: `dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Build FAIL (old `MainWindowViewModel` signature, missing `WorkspaceScreenHost`).

- [ ] **Step 3: Implement `WorkspaceScreenHost`, DI registrations, `MainWindowViewModel`, `MainWindow.axaml(.cs)`, `App.axaml(.cs)`**

- Create `CommonTool/Views/Controls/WorkspaceScreenHost.cs`:
  - Defines `ActiveSessionProperty` (`StyledProperty<ScreenTabSession?>`).
  - Whenever `ActiveSession` changes (or when the control detaches from the visual tree via `OnDetachedFromVisualTree`), explicitly detaches the current mounted `Control` (`var old = Content as Control; Content = null; if (old is not null) old.DataContext = null;`), then if `ActiveSession is { State: TabSessionState.Open }` creates `var view = ActiveSession.Descriptor.CreateView(); view.DataContext = ActiveSession.ViewModel; Content = view;`.
- Update `CommonTool/DependencyInjection/ServiceCollectionExtensions.cs`:
  - Register `ScreenDescriptor` entries for all 4 `ScreenKeys` (`CleanDesktop`, `RemoveDeploy`, `UploadMessage`, `CommandCatalog`) with explicit typed `() => new ...ScreenView()` factories.
  - Register `IScreenRegistry` (singleton), `ICommandResolver` (singleton), `ICommandCatalogService` (singleton), `IWorkspaceTabManager` (singleton), `IFilePickerService` -> `AvaloniaFilePickerService` (singleton).
  - Register all 4 Screen ViewModels as **Scoped** (`AddScoped<CleanDesktopScreenViewModel>()`, etc.) so every tab's `AsyncServiceScope` owns and disposes its ViewModel instance.
- Update `CommonTool/ViewModels/MainWindowViewModel.cs`:
  - Wire sidebar opening (`OpenScreenByKeyAsync(string screenKey)` -> `_tabManager.OpenScreenAsync(...)`), bottom-left command execution (`ExecuteCommandAsync()` -> `_commandResolver.ResolveAsync(CommandInput)` -> on failure record history + set `IsCommandError = true` + show exact error; on valid open tab -> record history with open outcome; on open failure show error), `SelectTab(ScreenTabSession)`, `CloseTabAsync(ScreenTabSession)`, `HistoryUp` / `HistoryDown` recall, and `ShutdownAsync()`.
  - Keep a clean design-time constructor for Avalonia XAML previewer (using an in-memory/stub setup that does not touch the user's real SQLite database).
- Update `CommonTool/App.axaml`:
  - Add Light (`Default`) and `Dark` theme brushes and styles for bottom tab items (`Button.tab-item`, `Button.tab-item.active`, `Button.tab-close-btn`), bottom-left command `TextBox`, and inline error text (`AppErrorTextBrush`, `AppTabBackgroundBrush`, `AppTabActiveBackgroundBrush`, `AppTabActiveBorderBrush`, `AppTabBarBackgroundBrush`).
- Update `CommonTool/Views/MainWindow.axaml` (Option 2: Split-Aligned Bottom):
  - `SplitView` left pane uses `Grid RowDefinitions="*,Auto"`:
    - Row 0: `ScrollViewer` with `Tools` header and 4 sidebar buttons (`Clean Desktop Shortcuts`, `Remove Deploy Folder`, `Upload Message`, `Command Catalog`) bound to `OpenScreenByKeyCommand` with `CommandParameter` set to each `ScreenKeys` value.
    - Row 1: Divider + docked bottom-left **Command** box (`TextBox` named `CommandInputBox` + `↵` run button + inline `TextBlock` displaying `CommandFeedbackMessage` styled red when `IsCommandError` is true).
  - `SplitView.Content` (right pane) uses `Grid RowDefinitions="*,Auto"`:
    - Row 0: `WorkspaceScreenHost` bound to `ActiveTab`, plus empty-state card visible when `!HasOpenTabs`.
    - Row 1: Bottom-pinned horizontal `ScrollViewer` + `ItemsControl` bound to `OpenTabs`, rendering each tab with click-to-activate (`SelectTabCommand`), active styling (`Classes.active`), and `×` close button (`CloseTabCommand`).
- Update `CommonTool/Views/MainWindow.axaml.cs`:
  - Remove legacy stub MQ fields/methods (`OnClick`, `SendMessage`, unused handlers).
  - Handle `KeyDown` on `CommandInputBox`: `Enter` executes `ExecuteCommandCommand`, `Up`/`Down` invoke `HistoryUpCommand`/`HistoryDownCommand`, `Escape` clears input & feedback.
  - Handle `Window.Closing`: if not yet shut down and `DataContext is MainWindowViewModel vm`, set `e.Cancel = true`, mark `_isShuttingDown = true`, `await vm.ShutdownAsync()`, detach `WorkspaceScreenHost` (`ActiveSession = null`), set `_shutdownCompleted = true`, and invoke `Close()`.
- Update `CommonTool/App.axaml.cs`:
  - Initialize SQLite schema on startup (`_serviceProvider.GetRequiredService<IDatabaseInitializer>().InitializeAsync().GetAwaiter().GetResult()`) and preload `MainWindowViewModel.InitializeAsync().GetAwaiter().GetResult()` before showing `MainWindow` (with clear Serilog error logging if startup fails).

- [ ] **Step 4: Run full build, single-file compatibility check, and complete test suite**

Run: `dotnet build CommonTool\CommonTool.csproj -c Release; dotnet run --project CommonTool.Tests\CommonTool.Tests.csproj`
Expected: Release build succeeds with 0 errors and ALL tests in `CommonTool.Tests` PASS (0 failed).

- [ ] **Step 5: Commit**

```bash
git add CommonTool CommonTool.Tests
git commit -m "feat: wire split-aligned bottom command workspace and safe window shutdown"
```
