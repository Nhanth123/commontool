# T24-Style Command Workspace Design

**Date:** 2026-12-29
**Status:** Ready for User Approval (builder check completed)
**Project:** CommonTool (.NET 10, Avalonia 12, CommunityToolkit.Mvvm, EF Core SQLite)

---

## 1. Intent and Why

Temenos T24 lets experienced users skip clicking through menus by typing compact commands (such as `ACCOUNT,EDIT`) directly into a command box to open screens on demand. `CommonTool` currently has a static left `Tools` sidebar with three buttons (`Clean Desktop Shortcuts`, `Remove Deploy Folder`, `Upload Message`) and a single `Status` pane on the right.

The goal of this project is to evolve `CommonTool` into a **T24-style command-driven multi-tab workspace**:
- A command box anchored at the **bottom-left** lets users open screens directly by typing a command and pressing Enter.
- Opened screens appear in the **right-hand workspace** as tabs pinned along the **bottom of the right pane**, supporting multiple open screens at once (including duplicate instances of the same command).
- Command names are **defined at the SQLite database table level** (not hardcoded in C#), so the user can decide and change initial/custom commands later without modifying or recompiling code—either directly in SQLite or via a built-in **Command Catalog** screen.
- Every screen open and close follows a **strict, leak-proof lifecycle** so resources, views, scoped services, and background operations are initialized safely and shut down completely.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **Split-aligned bottom layout (Option 2):** Left `Tools` sidebar stays on the left with the command box docked at its bottom; right pane displays the active screen on top with open tabs pinned along the bottom of the right pane.
- **Database-defined commands + Command Catalog screen:** Store command-to-screen mappings and command history in SQLite via `DataContext` (`Microsoft.EntityFrameworkCore.Sqlite`), keeping internal C# screen keys decoupled from user-facing command strings, and provide an in-app **Command Catalog** screen to view registered `ScreenKey` values and manage command rows.
- **Multi-tab workspace with duplicates allowed:** Typing a valid command opens a fresh independent tab every time, even if the same command is already open.
- **Clear error feedback:** Typing an unknown, disabled, or misconfigured command displays a clear inline message telling the user it is invalid and never opens a broken tab.
- **Deterministic, leak-free lifecycle:** Every open tab owns an isolated DI scope, cancellation token, and teardown sequence. Closing a tab—or exiting the application—cancels running work, detaches the view, clears `DataContext`, and disposes all scoped resources.
- **Preserve and modularize existing tools:** Turn the three existing tools (`Clean Desktop Shortcuts`, `Remove Deploy Folder`, `Upload Message`) into clean tabbed screens accessible from both the sidebar and DB-defined commands.

### Non-Goals
- Full T24 core banking protocol/syntax semantics (record IDs, `F3` auto-ID, `$NAU`/`$HIS` authorization states).
- Floating/tear-off multi-window docking, split side-by-side panes, or drag-and-drop tab reordering in v1.
- IBM MQ TLS certificate configuration or queue browsing/administration beyond managed-TCP message upload with optional username/password auth.

### Anti-Goals (Failure Conditions)
- **Memory leaks across open/close cycles:** Closed tabs leaving ViewModels, Views, bindings, event handlers, `CancellationTokenSource`, `DbContext`, or MQ resources rooted in memory.
- **Dirty shutdown:** Background tasks continuing to run or unmanaged resources (IBM MQ connections, file streams) staying open after a tab closes or the window exits.
- **Hardcoded command strings:** Requiring code edits/recompilation to rename or add command aliases for existing screens.
- **Silent failures or broken tabs:** Ignoring invalid commands without feedback, or adding a tab whose initialization failed.
- **Destructive action merely from opening a tab:** Opening a screen (especially with duplicate tabs allowed) must not silently delete files on disk before the user clicks Run/Confirm.

---

## 3. Existing Codebase Constraints

- **Stack:** .NET 10 (`net10.0`), Avalonia `12.0.1` (`AvaloniaUseCompiledBindingsByDefault=true`), `CommunityToolkit.Mvvm` `8.4.1`, `Microsoft.Extensions.DependencyInjection` `10.0.14`, `Microsoft.EntityFrameworkCore.Sqlite` `10.0.14`, `Serilog`, `IBMMQDotnetClient` `10.0.0.0`.
- **Single-file publish:** `CommonTool.csproj` targets `win-x64` with `PublishSingleFile=true` and `SelfContained=true`. Workspace screen view creation must use **explicit typed factories** rather than reflection (`ViewLocator.cs` is annotated `[RequiresUnreferencedCode]`).
- **Database:** `DataContext` is registered via `IDbContextFactory<DataContext>` with SQLite path `%LOCALAPPDATA%\CommonTool\CommonTool.db` (overridable via `databasePath` in `AddCommonToolServices` for isolated tests). `DataContext.OnModelCreating` already calls `ApplyConfigurationsFromAssembly`.
- **Theming:** `App.axaml` defines `Default` (Light) and `Dark` theme dictionaries (`AppContentBackgroundBrush`, `AppSidebarBackgroundBrush`, `AppCardBackgroundBrush`, `AppBorderBrush`, etc.). New UI controls must use these theme resources (and add matching Light/Dark tokens where needed).
- **Testing:** `CommonTool.Tests` uses a custom console test harness (`[Test]`, `Assert`, run with `dotnet run --project CommonTool.Tests`) with no external test framework packages.

---

## 4. Approaches Considered

| Approach | Summary | Trade-offs |
|---|---|---|
| **Approach 1 — Scoped Screen Registry + Managed Tab Sessions** | Typed `IScreenRegistry` in DI, per-tab `IServiceScope` + `CancellationTokenSource`, managed right-pane host + bottom tab strip, hardcoded command keys in code. | Strong leak protection and minimal moving parts, but command strings are fixed in code until refactored. |
| **Approach 2 — Standard Avalonia `TabControl` + Direct ViewModel Factory** | Built-in `TabControl` (`TabStripPlacement="Bottom"`), reflection-based `ViewLocator`, plain `IDisposable` ViewModels with no per-tab DI scope. | Fewest new classes, but weaker leak isolation (no per-tab DI scope for `DbContext`/MQ, presenter caching risks, reflection dependency). |
| **Approach 3 — Scoped Tab Sessions + SQLite-Backed Command Catalog & History *(Chosen)*** | Combines Approach 1's strict per-tab scoped lifecycle and typed screen registry with SQLite tables defining user-facing commands and command history, plus an in-app Command Catalog screen. | Adds EF Core entities, migration setup, and a catalog screen up front, but matches the user's goal of deciding/defining commands at the database table level while delivering full leak-safe tab management. |

**Decision:** The user selected **Approach 3**, with an in-app Command Catalog screen (`1A`), managed-TCP IBM MQ upload with per-tab queue overrides (`2A`), and idle-on-open `CleanDesktop` behavior (`3A`).

---

## 5. Architecture and Design

### 5.1 Window Layout (User Decision: Option 2 — Split-Aligned Bottom)

`MainWindow.axaml` uses a split-aligned two-column layout preserving the left `Tools` sidebar and turning the right side into a tabbed workspace:

```text
+-----------------------+--------------------------------------------------+
| Tools                 |  [ Active Screen Content Area ]                  |
| [Clean Desktop]       |                                                  |
| [Remove Deploy]       |   (Active tab's UserControl rendered here;       |
| [Upload Message]      |    empty-state hint shown when 0 tabs are open)  |
| [Command Catalog]     |                                                  |
| (scrollable menu)     |                                                  |
|                       |                                                  |
+-----------------------+--------------------------------------------------+
| Command               | [ CLEAN,DESKTOP x ] [ MQ,UPLOAD x ] [ ... ]      |
| > [ input box   ] [↵] |  <-- Bottom-pinned scrollable tab strip          |
| (inline error/status) |                                                  |
+-----------------------+--------------------------------------------------+
```

- **Left Pane (`SplitView.Pane`):**
  - Top: `Tools` header + sidebar buttons (`Clean Desktop Shortcuts`, `Remove Deploy Folder`, `Upload Message`, `Command Catalog`) opening each screen by its internal `ScreenKey` through the same managed tab session pipeline.
  - Bottom (docked inside the left pane): Command toolbox containing a `Command` label, single-line command `TextBox` + submit button (`Enter` submits), and a compact inline feedback area directly beneath the input for unknown-command errors or open failures.
- **Right Pane:**
  - Top (`Row="*"`): Managed active-screen content host displaying the currently selected `ScreenTabSession`'s View. When `OpenTabs` is empty, displays a clean empty-state card explaining how to open a tool from the sidebar or type a command (and pointing to `Command Catalog` to configure commands).
  - Bottom (`Row="Auto"`): Horizontal scrollable tab strip aligned strictly under the right pane. Each tab shows its label and an explicit `×` close button, with clear active-tab highlight.

### 5.2 Database Schema (SQLite via EF Core `DataContext`)

Internal C# code identifies screen implementations by a stable **`ScreenKey`** (`CleanDesktop`, `RemoveDeploy`, `UploadMessage`, `CommandCatalog`). The SQLite database owns the **user-facing command names** that map to those `ScreenKey` values.

#### Table 1: `CommandDefinitions`
| Column | Type | Constraints | Notes |
|---|---|---|---|
| `Id` | `INTEGER` | PK, autoincrement | Surrogate key |
| `CommandText` | `TEXT` | Required, max 128 | Display/original command string defined by the user (e.g., `CLEAN,DESKTOP`) |
| `NormalizedCommandText` | `TEXT` | **SQLite stored generated column** (`GENERATED ALWAYS AS (UPPER(TRIM(CommandText))) STORED`), **UNIQUE index** | Ensures case-insensitive uniqueness and guarantees raw SQLite `INSERT`/`UPDATE` statements never drift out of sync with `CommandText` |
| `ScreenKey` | `TEXT` | Required, max 64 | Target registered screen key in `IScreenRegistry` |
| `DisplayTitle` | `TEXT` | Nullable, max 128 | Optional tab title override; defaults to `CommandText` |
| `Description` | `TEXT` | Nullable, max 500 | Optional help/description text |
| `IsEnabled` | `INTEGER` (bool) | Required, `DEFAULT 1` | Allows disabling a command without deleting the row |
| `CreatedAtUtc` | `TEXT` (DateTime) | Required, `DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))` | UTC timestamp (safe for raw SQLite inserts) |
| `UpdatedAtUtc` | `TEXT` (DateTime) | Required, `DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))` | UTC timestamp (safe for raw SQLite inserts) |

#### Table 2: `CommandHistory`
| Column | Type | Constraints | Notes |
|---|---|---|---|
| `Id` | `INTEGER` | PK, autoincrement | Surrogate key |
| `RawInput` | `TEXT` | Required, max 256 | Exact text typed into the command box |
| `ResolvedCommandText` | `TEXT` | Nullable, max 128 | Matched `CommandText` if resolved |
| `ResolvedScreenKey` | `TEXT` | Nullable, max 64 | Target `ScreenKey` if resolved |
| `Succeeded` | `INTEGER` (bool) | Required | Whether the screen opened cleanly |
| `ErrorMessage` | `TEXT` | Nullable, max 500 | Error message when command failed or was unknown |
| `ExecutedAtUtc` | `TEXT` (DateTime) | Required, indexed, `DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now'))` | UTC timestamp (for Up/Down recall & auditing) |

#### Schema Initialization & Seeding *(Assistant Calls)*
- **Schema bootstrap (Assistant Call):** Use EF Core `MigrateAsync()` with an initial migration committed in `CommonTool/Database/Migrations/`, invoked on app startup via `IDatabaseInitializer`. This allows future schema additions to upgrade an existing `%LOCALAPPDATA%\CommonTool\CommonTool.db` without wiping user-defined commands.
- **Empty initial `CommandDefinitions` table (User intent + Assistant Call):** No hardcoded initial command strings are seeded in C#. Users start with sidebar buttons working immediately (including `Command Catalog` to define their preferred command strings right away) or may insert rows directly into SQLite (`INSERT INTO CommandDefinitions (CommandText, ScreenKey) VALUES ('...', 'CleanDesktop');`). Lookups query SQLite live via `IDbContextFactory<DataContext>`, so newly added or updated commands work immediately with no app restart.

### 5.3 Command Resolution & Execution Flow

1. User types text into the bottom-left command box and presses `Enter` (or clicks Run).
2. Input is trimmed. If empty/whitespace, ignore without error or history entry.
3. `ICommandResolver` normalizes input (`Trim().ToUpperInvariant()`) and queries `CommandDefinitions` via a short-lived `DataContext` from `IDbContextFactory<DataContext>` (`await using`).
4. **Validation outcomes:**
   - **No matching row:** Record failed entry in `CommandHistory`, display clear inline error: `"Unknown command '<input>'."` (no tab created, command box keeps focus for quick correction).
   - **Row exists with `IsEnabled == false`:** Record failed entry, display `"Command '<CommandText>' is disabled."` (no tab created).
   - **Row's `ScreenKey` is not registered in `IScreenRegistry`:** Record failed entry, display `"Command '<CommandText>' maps to unknown screen '<ScreenKey>'."` (no tab created).
   - **Valid & enabled:** Proceed to `IWorkspaceTabManager.OpenScreenAsync(...)`.
5. **Duplicate handling (User decision):** Always opens a **new independent `ScreenTabSession`**, even if one or more tabs for the same command/screen are already open. *(Assistant Call: when a tab with the same base title is already open, label subsequent instances `<Title> (2)`, `<Title> (3)` using the lowest unused suffix so tabs remain distinguishable along the bottom bar.)*
6. On successful open: clear the command input and any prior error message, and record a succeeded entry in `CommandHistory`.

### 5.4 Strict Screen Open, Close, and Memory-Leak Prevention Lifecycle

Every open tab follows a strict state machine: `Opening -> Open -> Closing -> Closed`.

#### Core Abstractions
- **`ScreenDescriptor` & `IScreenRegistry`:**
  - Maps `ScreenKey` (case-insensitive) to: `ScreenKey`, `DefaultTitle`, `Description`, `ViewModelType`, and `Func<Control> CreateView`.
  - Registered in `ServiceCollectionExtensions.AddCommonToolServices`. No reflection or `ViewLocator` lookup is used for workspace tabs.
- **`ScreenViewModelBase : ViewModelBase, IAsyncDisposable, IDisposable`:**
  - Receives a per-tab `CancellationToken LifetimeToken` (from the session's `CancellationTokenSource`) so every screen async command and service call honors tab cancellation.
  - Lifecycle hooks:
    - `Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)` — validates preconditions and loads initial screen state *before* the tab is committed to `OpenTabs`.
    - `Task ShutdownAsync()` — stops in-flight screen work and releases screen-owned resources before disposal.
  - Idempotent disposal guarded via `Interlocked.Exchange` so `Dispose` / `DisposeAsync` can safely run once even under error or concurrent shutdown paths.
- **`ScreenTabSession`:**
  - Owns: `Guid SessionId`, `string ScreenKey`, `string CommandText`, `string Title`, `AsyncServiceScope Scope`, `CancellationTokenSource LifetimeCts`, `ScreenViewModelBase ViewModel`, and `TabSessionState State`.

#### Open Sequence (Atomic — Zero Half-Open Tabs)
1. Validate `ScreenKey` exists in `IScreenRegistry`.
2. Create `AsyncServiceScope` via `IServiceScopeFactory.CreateAsyncScope()`.
3. Create `CancellationTokenSource` for the tab.
4. Resolve `ScreenViewModelBase` from `scope.ServiceProvider` (ensuring any scoped dependencies such as `DbContext` or per-tab services live strictly inside this tab's scope).
5. Attach `LifetimeCts.Token` and invoke `await viewModel.InitializeAsync(context, cts.Token)`.
6. **If any step (2–5) throws or fails:**
   - Log the error with Serilog.
   - Immediately cancel `cts`, call `DisposeAsync` on the ViewModel (if created), dispose `scope`, and dispose `cts`.
   - Do **not** add the session to `OpenTabs`.
   - Surface a clear error message in the bottom-left feedback area.
7. **Only after initialization succeeds:** assign display title, add session to `OpenTabs`, and set `ActiveTab = session`.

#### View Hosting & Detachment (Avalonia Leak Defense)
- Do **not** use Avalonia `TabControl` with `ViewLocator` caching.
- Use a dedicated right-pane host (`WorkspaceScreenHost` / managed `ContentControl`) synced with `ActiveTab`:
  - On `ActiveTab` change (tab switch or close):
    1. If a previous `Control` is mounted, detach it (`Content = null`) and set `previousView.DataContext = null` so compiled bindings and visual event subscriptions immediately release the ViewModel.
    2. If the new `ActiveTab` is non-null, instantiate its `Control` via `ScreenDescriptor.CreateView()`, assign `view.DataContext = activeTab.ViewModel`, and mount it in the host.
  - Background open tabs preserve all state inside their `ViewModel` without holding a live visual tree; closed tabs retain zero visual or ViewModel references.

#### Close Sequence (Single Tab & Window Shutdown)
1. Atomically transition `Open -> Closing` (ignore re-entrant close calls).
2. Cancel `session.LifetimeCts` immediately so in-flight async operations abort cleanly.
3. If `session` is `ActiveTab`, select the nearest remaining tab (or `null` if last tab) so the host detaches the View and clears `DataContext` immediately.
4. Remove `session` from `OpenTabs`.
5. Execute teardown in a `try / finally` chain so every cleanup step runs even if `ShutdownAsync` throws:
   - `await session.ViewModel.ShutdownAsync()`
   - `await session.ViewModel.DisposeAsync()`
   - `await session.Scope.DisposeAsync()`
   - `session.LifetimeCts.Dispose()`
   - Transition `State = Closed` and log closure with Serilog.
6. **Window exit (`MainWindow.Closing`):**
   - If open tabs exist and workspace shutdown has not run yet, cancel the initial close event once, `await workspaceTabManager.ShutdownAllAsync()` (tearing down every open tab cleanly), and then re-invoke `Close()` so `App` cleanly disposes the root `ServiceProvider`.

### 5.5 Registered Screens (v1)

Four screens are registered in `IScreenRegistry` and accessible from the left `Tools` sidebar as well as any user-defined commands in `CommandDefinitions`:

1. **`CleanDesktop`** (`CleanDesktopScreenViewModel` / `CleanDesktopScreenView`) — *User decision `3A`*:
   - Opens **idle** (never auto-deletes on tab open).
   - Displays effective desktop path, status card, busy progress bar, and an explicit **Clean Desktop Shortcuts** button that calls `ICleanupService.RemoveDesktopShortcutsAsync(LifetimeToken)`.
2. **`RemoveDeploy`** (`RemoveDeployScreenViewModel` / `RemoveDeployScreenView`):
   - Shows configured `DeployFolderPath`, action button, inline danger confirmation card (`Confirm Delete` / `Cancel`), busy indicator, and status output calling `ICleanupService.RemoveDeployFolderAsync(LifetimeToken)`.
3. **`UploadMessage`** (`UploadMessageScreenViewModel` / `UploadMessageScreenView`) — *User decision `2A`*:
   - Moves MQ logic out of `MainWindow.axaml.cs` into a dedicated `IMqUploadService` + `IbmMqOptions` (bound to the `IbmMq` section in `appsettings.json`: `HostName`, `Port`, `Channel`, `QueueManagerName`, `QueueName`, plus optional `UserId` and `Password`).
   - Connects via `MQC.TRANSPORT_MQSERIES_MANAGED` (`HOST_NAME_PROPERTY`, `PORT_PROPERTY`, `CHANNEL_PROPERTY`, adding `USER_ID_PROPERTY` / `PASSWORD_PROPERTY` only when `UserId` is configured). *(Assistant Call: never log `Password` in Serilog output.)*
   - Screen provides a message file path `TextBox` + **Browse...** button (using Avalonia's `TopLevel.StorageProvider.OpenFilePickerAsync`), per-tab editable `QueueManagerName` and `QueueName` fields pre-filled from `IbmMqOptions`, busy progress indicator, and upload status summary.
   - Streams lines with `File.ReadLines`, observes `LifetimeToken` cancellation between messages, and guarantees `MQQueue.Close()` + `MQQueueManager.Disconnect()` in `finally` on completion, error, or tab close.
4. **`CommandCatalog`** (`CommandCatalogScreenViewModel` / `CommandCatalogScreenView`) — *User decision `1A`*:
   - Backed by `ICommandCatalogService` (using `IDbContextFactory<DataContext>`).
   - Displays all available registered `ScreenKey` values (from `IScreenRegistry`, with descriptions) and the live list of `CommandDefinitions` rows from SQLite.
   - Supports **Add**, **Edit**, **Enable/Disable**, **Delete**, and **Refresh** directly inside `CommonTool`, validating non-empty command text, case-insensitive uniqueness, and valid `ScreenKey` selection before saving.

---

## 6. Verification & Testing Strategy

All automated tests run via `dotnet run --project CommonTool.Tests` using the existing custom `[Test]` runner:
- **Database & Migration Tests:**
  - Applying EF Core migrations on a fresh temp SQLite DB creates `CommandDefinitions` and `CommandHistory`.
  - Raw SQL `INSERT INTO CommandDefinitions (CommandText, ScreenKey) VALUES ('  clean,desktop  ', 'CleanDesktop')` succeeds via SQLite defaults and populates `NormalizedCommandText = 'CLEAN,DESKTOP'`, enforcing case-insensitive uniqueness.
  - `ICommandCatalogService` CRUD (add, update, duplicate rejection, invalid `ScreenKey` rejection, toggle enabled, delete) and `ICommandResolver` lookup + `CommandHistory` logging.
- **Tab Session Lifecycle Tests:**
  - Valid command opens tab; duplicate command opens a second independent tab with distinct ViewModel + DI scope and numbered title.
  - Unknown command, disabled command, and command referencing an unregistered `ScreenKey` return clear error messages without adding a tab.
  - Failed `InitializeAsync` rolls back cleanly: disposes ViewModel + `AsyncServiceScope`, leaves `OpenTabs` unchanged, and surfaces the error.
- **Shutdown & Memory-Leak Tests:**
  - Closing a tab during an active async operation cancels `LifetimeToken`, awaits `ShutdownAsync`, and disposes scoped services.
  - `ShutdownAllAsync` tears down all open tabs cleanly.
  - **`WeakReference` GC Reclamation Test:** Open a tab, run an operation, close the tab, drop strong references, force `GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();`, and assert both the screen ViewModel and its scoped service instance are collected (`IsAlive == false`).
- **Screen ViewModel & Service Tests:**
  - `CleanDesktopScreenViewModel` (starts idle, runs on button command, respects cancellation), `RemoveDeployScreenViewModel` (confirmation flow + cancel), `UploadMessageScreenViewModel` (default config pre-fill, per-tab queue override validation, missing file handling, mocked `IMqUploadService` call & cancellation), `CommandCatalogScreenViewModel`, and `MainWindowViewModel` command dispatch + sidebar opening.

---

## 7. Assistant Calls Summary (for User Review)

The following implementation-adjacent calls were made and marked in this spec — let me know if you want any changed before planning:
1. **EF Core Migrations on startup (`MigrateAsync`)** instead of `EnsureCreatedAsync`, so future schema changes preserve user-defined commands in `%LOCALAPPDATA%\CommonTool\CommonTool.db`.
2. **SQLite stored generated `NormalizedCommandText` + default UTC timestamps**, so both the in-app Command Catalog screen and raw SQLite `INSERT`/`UPDATE` commands stay 100% in sync.
3. **Empty initial `CommandDefinitions` table** (no hardcoded command strings in C#); sidebar buttons work immediately so you can open `Command Catalog` (or edit SQLite) and name your commands however you like.
4. **Duplicate tab numbering (`<Title> (2)`, `<Title> (3)`)** when multiple instances of the same command/screen are open at once.
5. **Never log `IbmMqOptions.Password`** in Serilog output.

---

## 8. What Is Left to the Builder

- Exact folder/namespace organization for screens, workspace services, entities, and EF Core configurations/migrations.
- Visual polish for the bottom-left command box, error banner, Command Catalog grid/form, and bottom tab strip (spacing, hover/active states, scroll behavior) using `App.axaml` light/dark theme tokens.
- Optional keyboard ergonomics in the command box (e.g., `Up`/`Down` arrow cycling through `CommandHistory`, `Ctrl+L` focus shortcut, `Ctrl+W` close active tab, `Esc` to clear input/error).
- Specific JIT-safe helper method isolation for `WeakReference` GC tests in Debug builds.
