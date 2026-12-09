using System.Collections.ObjectModel;
using System.Text.Json;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DbClone.Application.DTOs;
using DbClone.Application.Interfaces;
using DbClone.Application.Models;
using DbClone.UI.Models;
using DbClone.UI.Services;
using DbClone.UI.Views;
using CanonicalModel.Enums;
using CanonicalModel.Platforms;

namespace DbClone.UI.ViewModels;

/// <summary>
/// ViewModel for the unified connection manager window.
/// Manages both Connections tab and Groups tab state.
/// </summary>
public sealed partial class UnifiedConnectionManagerViewModel : ObservableObject
{
    // ── Bulk Export / Import All ──────────────────────────────────────────────

    private static readonly JsonSerializerOptions BackupJsonOptions = new()
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

    /// <summary>Session-scoped memory for the last active tab index.</summary>
    private static int s_lastTabIndex;

    private readonly IBackupEncryptionService _backupEncryptionService;

    /// <summary>
    /// The only thing this view model writes through. The last parameter of the constructor with a
    /// fallback to the stateless instance, so the hand-built graphs in tests stay one line: a
    /// credential export the tests never run does not need a fake.
    /// </summary>
    private readonly IFileService _files;

    private readonly IConnectionStore _connectionStore;

    private readonly IConnectionTextService _connectionStringService;

    private readonly IConnectionExportService _exportService;

    private readonly IConnectionGroupStore _groupStore;

    private readonly IConnectionImportService _importService;

    private readonly IServerAdminService _serverAdmin;

    private readonly IPlatformService _platformService;

    private readonly ISettingsService? _settingsService;

    [ObservableProperty]
    private string? _browseDatabasesError;

    [ObservableProperty]
    private string _connectionSearchText;

    private string? _editingConnectionId;

    private string? _editingGroupId;

    /// <summary>Connection id requested at construction; re-asserted after the view loads.</summary>
    private string? _initialConnectionId;

    /// <summary>Group id requested at construction; re-asserted after the view loads.</summary>
    private string? _initialGroupId;

    [ObservableProperty]
    private string _formBackupName;

    [ObservableProperty]
    private string? _formColor;

    [ObservableProperty]
    private string? _formConnectionType;

    [ObservableProperty]
    private string _formDatabaseName;

    [ObservableProperty]
    private string _formHost;

    // ── Connection form fields ──────────────────────────────────────────────────

    [ObservableProperty]
    private string _formName;

    [ObservableProperty]
    private string _formNotes;

    [ObservableProperty]
    private string _formPassword;

    [ObservableProperty]
    private string _formPort;

    [ObservableProperty]
    private string _formSslMode;

    [ObservableProperty]
    private string _formUsername;

    [ObservableProperty]
    private string? _groupFormColor;

    [ObservableProperty]
    private SavedConnection? _groupFormDestinationConnection;

    // ── Group form fields ───────────────────────────────────────────────────────

    [ObservableProperty]
    private string _groupFormName;

    [ObservableProperty]
    private string _groupFormNotes;

    [ObservableProperty]
    private SavedConnection? _groupFormSourceConnection;

    [ObservableProperty]
    private string _groupSearchText;

    [ObservableProperty]
    private string? _groupValidationError;

    /// <summary>
    /// What a text/clipboard import had to assume, or why it imported nothing; null when the
    /// import was complete. Shown under the connection list so an import never ends silently.
    /// </summary>
    [ObservableProperty]
    private string? _importMessage;

    [ObservableProperty]
    private bool _isBrowsingDatabases;

    [ObservableProperty]
    private bool _isEditingConnection;

    [ObservableProperty]
    private bool _isEditingGroup;

    [ObservableProperty]
    private string _portValidationError;

    [ObservableProperty]
    private SavedConnection? _selectedConnection;

    [ObservableProperty]
    private string? _selectedDiscoveredDatabase;

    [ObservableProperty]
    private ConnectionGroup? _selectedGroup;

    // ── Tab management ──────────────────────────────────────────────────────────

    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private string _testResult;

    /// <summary>All available connections for source/destination dropdowns.</summary>
    public ObservableCollection<SavedConnection> AvailableConnections { get; } = [];

    /// <summary>Platform entries loaded from .platform files (for the type dropdown).</summary>
    public IReadOnlyList<PlatformEntry> ConnectionTypeValues { get; }

    // ── Browse databases ────────────────────────────────────────────────────────

    /// <summary>Databases discovered on the current server.</summary>
    public ObservableCollection<string> DiscoveredDatabases { get; } = [];

    // ── Connections tab — list and search ────────────────────────────────────────

    /// <summary>Filtered and sorted connections for display.</summary>
    public ObservableCollection<SavedConnection> FilteredConnections { get; } = [];

    // ── Groups tab — list and search ────────────────────────────────────────────

    /// <summary>Filtered and sorted groups for display.</summary>
    public ObservableCollection<ConnectionGroup> FilteredGroups { get; } = [];

    // ── Static data ─────────────────────────────────────────────────────────────

    /// <summary>The TLS choices the engine that hosts the form's platform offers, supplied by its adapter.</summary>
    public IReadOnlyList<string> SslModeValues { get; private set; }

    public UnifiedConnectionManagerViewModel(
        IConnectionStore connectionStore,
        IConnectionGroupStore groupStore,
        IConnectionTextService connectionStringService,
        IServerAdminService serverAdmin,
        IConnectionImportService importService,
        IConnectionExportService exportService,
        IBackupEncryptionService backupEncryptionService,
        IPlatformService platformService,
        int initialTab = 0,
        string? selectGroupId = null,
        string? selectConnectionId = null,
        ISettingsService? settingsService = null,
        IFileService? files = null)
    {
        _connectionStore = connectionStore;
        _groupStore = groupStore;
        _connectionStringService = connectionStringService;
        _serverAdmin = serverAdmin;
        _importService = importService;
        _exportService = exportService;
        _settingsService = settingsService;
        _backupEncryptionService = backupEncryptionService;
        _platformService = platformService;
        _files = files ?? FileService.Instance;

        // Populate the connection type dropdown from .platform files
        ConnectionTypeValues = _platformService.GetAllPlatforms();
        var defaultPlatformId = ConnectionTypeValues.FirstOrDefault()?.Id;

        // The TLS choices belong to the engine that hosts the form's platform, so the list follows
        // the platform selection rather than "the" engine — with no engine it is empty.
        SslModeValues = connectionStringService.GetSecurityOptions(defaultPlatformId);

        // Initialize tab: explicit navigation requests take priority over
        // session memory — editing a connection must always land on the
        // Connections tab, editing a group on the Groups tab.
        if (!string.IsNullOrEmpty(selectConnectionId))
            _selectedTabIndex = 0;
        else if (!string.IsNullOrEmpty(selectGroupId))
            _selectedTabIndex = 1;
        else
            _selectedTabIndex = initialTab == 0 ? s_lastTabIndex : initialTab;

        // Set default form values from the active engine's platform defaults, never an
        // engine value written in the UI. No engine installed means no default port (0),
        // which an empty box states honestly.
        var connectionDefaults = _platformService.GetConnectionDefaults(defaultPlatformId);
        _formHost = "localhost";
        _formPort = connectionDefaults.Port > 0 ? connectionDefaults.Port.ToString() : string.Empty;
        _formUsername = connectionDefaults.Username;
        _formPassword = string.Empty;
        _formSslMode = connectionDefaults.SslMode;
        _formConnectionType = defaultPlatformId;
        _formName = string.Empty;
        _formDatabaseName = string.Empty;
        _formBackupName = string.Empty;
        _formNotes = string.Empty;
        _connectionSearchText = string.Empty;
        _testResult = string.Empty;
        _portValidationError = string.Empty;

        // Set default group form values
        _groupSearchText = string.Empty;
        _groupFormName = string.Empty;
        _groupFormNotes = string.Empty;

        // Subscribe to store changes
        _connectionStore.Changed += OnConnectionStoreChanged;
        _groupStore.Changed += OnGroupStoreChanged;

        // Initial load
        RefreshFilteredConnections();
        RefreshAvailableConnections();
        RefreshFilteredGroups();

        // Pre-select a specific connection if requested, otherwise auto-select first
        _initialConnectionId = selectConnectionId;
        if (!string.IsNullOrEmpty(selectConnectionId))
        {
            var target = FilteredConnections.FirstOrDefault(c => c.Id == selectConnectionId);
            if (target != null)
                SelectedConnection = target;
            else if (FilteredConnections.Count > 0)
                SelectedConnection = FilteredConnections[0];
        }
        else if (FilteredConnections.Count > 0)
            SelectedConnection = FilteredConnections[0];

        // Pre-select a specific group if requested
        _initialGroupId = selectGroupId;
        if (!string.IsNullOrEmpty(selectGroupId))
        {
            var target = FilteredGroups.FirstOrDefault(g => g.Id == selectGroupId);
            if (target != null)
                SelectedGroup = target;
        }
        // Auto-select first group if Groups tab is active and nothing selected yet
        else if (_selectedTabIndex == 1 && FilteredGroups.Count > 0)
            SelectedGroup = FilteredGroups[0];
    }

    /// <summary>
    /// Re-asserts the requested pre-selection after the view has loaded.
    /// Tab content is materialized lazily, so the list bindings may not be
    /// active when the constructor runs and the initial selection can be
    /// lost; the window calls this once on Loaded to guarantee it sticks.
    /// </summary>
    public void ApplyInitialSelection()
    {
        if (!string.IsNullOrEmpty(_initialConnectionId))
        {
            var target =
                FilteredConnections.FirstOrDefault(c => c.Id == _initialConnectionId);
            if (target != null && !ReferenceEquals(SelectedConnection, target))
                SelectedConnection = target;
        }

        if (!string.IsNullOrEmpty(_initialGroupId))
        {
            var target = FilteredGroups.FirstOrDefault(g => g.Id == _initialGroupId);
            if (target != null && !ReferenceEquals(SelectedGroup, target))
                SelectedGroup = target;
        }
    }

    /// <summary>
    /// Exports all connections and groups to a JSON backup file.
    /// If a password is provided, the file is AES-256 encrypted. Without one the file is
    /// plain JSON, so passwords are left out of it: a backup that anyone can open must not
    /// carry every credential in clear text.
    /// </summary>
    public void ExportAllToPath(string filePath, string? password = null)
    {
        var encrypted = !string.IsNullOrEmpty(password);
        var connections = _connectionStore.GetAll();
        var groups = _groupStore.GetAll();

        var backup = new ConnectionBackupDto
                         {
                             Version = 1,
                             ExportedAt = DateTime.UtcNow,
                             Connections =
                                 connections.Select(c => new ConnectionBackupItem
                                                             {
                                                                 Id = c.Id,
                                                                 Name = c.Name,
                                                                 Host = c.Host,
                                                                 Port = c.Port,
                                                                 DatabaseName = c.DatabaseName,
                                                                 Username = c.Username,
                                                                 Password =
                                                                     encrypted
                                                                         ? c.Password
                                                                         : string.Empty,
                                                                 SslMode = c.SslMode,
                                                                 ConnectionType = c.ConnectionType,
                                                                 Notes = c.Notes,
                                                                 BackupName = c.BackupName,
                                                                 Folder = c.Folder,
                                                                 Color = c.Color
                                                             }).ToList(),
                             Groups = groups.Select(g => new GroupBackupItem
                                                             {
                                                                 Id = g.Id,
                                                                 Name = g.Name,
                                                                 SourceConnectionId =
                                                                     g.SourceConnectionId,
                                                                 DestinationConnectionId =
                                                                     g.DestinationConnectionId,
                                                                 Notes = g.Notes,
                                                                 Color = g.Color
                                                             }).ToList()
                         };

        var json = JsonSerializer.Serialize(backup, BackupJsonOptions);

        if (encrypted)
            _backupEncryptionService.WriteEncrypted(filePath, json, password!);
        else
            _files.WriteAllText(filePath, json);
    }

    /// <summary>Exports the selected connection to a file chosen via SaveFileDialog.</summary>
    public void ExportSelectedToFile()
    {
        if (SelectedConnection is null) return;

        var exported = ExportSelectedAsDefault();

        var dialog = new Microsoft.Win32.SaveFileDialog
                         {
                             Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
                             DefaultExt = ".txt",
                             FileName = $"{SelectedConnection.Name}.txt"
                         };

        if (dialog.ShowDialog() == true)
            _files.WriteAllText(dialog.FileName, exported);
    }

    /// <summary>
    /// Imports all connections and groups from a JSON backup file.
    /// Automatically detects encrypted files and decrypts with the provided password.
    /// </summary>
    public (int connections, int groups) ImportAllFromPath(string filePath, string? password = null)
    {
        var json = _backupEncryptionService.ReadBackup(filePath, password);
        var backup = JsonSerializer.Deserialize<ConnectionBackupDto>(json, BackupJsonOptions);

        if (backup?.Connections is null)
            return (0, 0);

        int connCount = 0;
        int groupCount = 0;

        foreach (var item in backup.Connections)
        {
            var conn = new SavedConnection
                           {
                               Id = item.Id,
                               Name = item.Name,
                               Host = item.Host,
                               Port = item.Port,
                               DatabaseName = item.DatabaseName,
                               Username = item.Username,
                               // An unencrypted backup carries no passwords. Keeping the one already
                               // stored under this Id stops a re-import from wiping credentials the
                               // file never had a chance to restore.
                               Password = string.IsNullOrEmpty(item.Password)
                                              ? _connectionStore.GetById(item.Id)?.Password ?? string.Empty
                                              : item.Password,
                               SslMode = item.SslMode,
                               ConnectionType = item.ConnectionType,
                               Notes = item.Notes,
                               BackupName = item.BackupName,
                               Folder = item.Folder,
                               Color = item.Color
                           };
            _connectionStore.Save(conn);
            connCount++;
        }

        if (backup.Groups is not null)
        {
            foreach (var item in backup.Groups)
            {
                var group = new ConnectionGroup
                                {
                                    Id = item.Id,
                                    Name = item.Name,
                                    SourceConnectionId = item.SourceConnectionId,
                                    DestinationConnectionId = item.DestinationConnectionId,
                                    Notes = item.Notes,
                                    Color = item.Color
                                };
                _groupStore.Save(group);
                groupCount++;
            }
        }

        return (connCount, groupCount);
    }

    /// <summary>Imports a connection from raw text (used by Import from File / Clipboard).
    /// Whatever the import had to assume, or the reason it could not import at all, is put on
    /// <see cref="ImportMessage"/> — the same report the import dialog shows.</summary>
    public void ImportFromText(string text)
    {
        ImportMessage = null;
        if (string.IsNullOrWhiteSpace(text)) return;

        ImportResult result;
        try
        {
            result = _importService.Import(text);
        }
        catch
        {
            ImportMessage = "No connection string was recognized in the text.";
            return;
        }

        var report = DescribeWarnings(result);

        if (result.Success && result.Connection is not null)
        {
            var saved = MapToSavedConnection(result.Connection);
            _connectionStore.Save(saved);
            SelectedConnection = FilteredConnections.FirstOrDefault(c => c.Id == saved.Id);
        }

        ImportMessage = report;
    }

    /// <summary>The warnings an import produced, as one line of status text, or null if none.</summary>
    private static string? DescribeWarnings(ImportResult result) =>
        result.Warnings.Count == 0
            ? null
            : string.Join(" ", result.Warnings.Select(w => w.Message));

    /// <summary>
    /// Checks whether a backup file is encrypted.
    /// </summary>
    public bool IsBackupEncrypted(string filePath) =>
        _backupEncryptionService.IsEncrypted(filePath);

    [RelayCommand]
    private async Task BrowseDatabasesAsync(CancellationToken ct)
    {
        BrowseDatabasesError = null;
        DiscoveredDatabases.Clear();
        IsBrowsingDatabases = true;

        try
        {
            var port = int.TryParse(FormPort, out var p) ? p : _platformService.GetConnectionDefaults(FormConnectionType).Port;
            var info = new ConnectionInfo(
                FormHost,
                port,
                string.Empty,
                FormUsername,
                FormPassword,
                FormSslMode);
            var databases = await _serverAdmin.ListDatabasesAsync(info, ct);

            if (databases.Count == 0)
            {
                BrowseDatabasesError = "No databases found or could not connect.";
            }
            else
            {
                foreach (var db in databases)
                    DiscoveredDatabases.Add(db);
            }
        }
        catch (OperationCanceledException)
        {
            IsBrowsingDatabases = false;
        }
        catch (Exception ex)
        {
            BrowseDatabasesError = $"Error: {ex.Message}";
        }
    }

    /// <summary>
    /// Builds a <see cref="DatabaseConnection"/> from the current form values so that
    /// export reflects exactly what the user sees — including a password that has been
    /// typed into the form but not yet saved to the store.
    /// </summary>
    private DatabaseConnection BuildDatabaseConnectionFromForm()
    {
        // The export is written for the engine that hosts the form's platform; naming it here is what
        // lets the export work when several engines are installed.
        var sslMode = _connectionStringService.ToSslMode(FormSslMode, FormConnectionType);

        if (!int.TryParse(FormPort, out var port) || port <= 0)
            port = _platformService.GetConnectionDefaults(FormConnectionType).Port;

        return new DatabaseConnection
                   {
                       Name = FormName.Trim(),
                       Provider = _connectionStringService.GetDialect(FormConnectionType),
                       Host = FormHost.Trim(),
                       Port = port,
                       Database = FormDatabaseName.Trim(),
                       Username = FormUsername.Trim(),
                       Password = string.IsNullOrEmpty(FormPassword) ? null : FormPassword,
                       SslMode = sslMode
                   };
    }

    [RelayCommand]
    private void CloseBrowseDatabases()
    {
        IsBrowsingDatabases = false;
        DiscoveredDatabases.Clear();
        BrowseDatabasesError = null;
    }

    // ── Backup DTOs ──────────────────────────────────────────────────────────

    private sealed class ConnectionBackupDto
    {
        public List<ConnectionBackupItem> Connections { get; set; } = [];

        public DateTime ExportedAt { get; set; }

        public List<GroupBackupItem> Groups { get; set; } = [];

        public int Version { get; set; }
    }

    private sealed class ConnectionBackupItem
    {
        public string BackupName { get; set; } = string.Empty;

        public string? Color { get; set; }

        public string? ConnectionType { get; set; }

        public string DatabaseName { get; set; } = string.Empty;

        public string Folder { get; set; } = "Local";

        public string Host { get; set; } = "localhost";

        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Notes { get; set; } = string.Empty;

        public string? Password { get; set; }

        public string Port { get; set; } = string.Empty;

        public string SslMode { get; set; } = string.Empty;

        public string Username { get; set; } = string.Empty;
    }

    [RelayCommand]
    private void DeleteConnection()
    {
        if (SelectedConnection is null) return;
        _connectionStore.Delete(SelectedConnection.Id);
        NewConnection();
    }

    [RelayCommand]
    private void DeleteGroup()
    {
        if (SelectedGroup is null) return;
        _groupStore.Delete(SelectedGroup.Id);
        NewGroup();
    }

    [RelayCommand]
    private void DuplicateConnection()
    {
        if (SelectedConnection is null) return;

        var name = string.IsNullOrWhiteSpace(FormName) ? string.Empty : $"{FormName} - Copy";

        var clone = new SavedConnection
                        {
                            Id = Guid.NewGuid().ToString("N"),
                            Name = name,
                            Host = FormHost.Trim(),
                            Port = FormPort.Trim(),
                            DatabaseName = FormDatabaseName.Trim(),
                            Username = FormUsername.Trim(),
                            Password = FormPassword,
                            SslMode = FormSslMode,
                            ConnectionType = FormConnectionType,
                            Notes = FormNotes.Trim(),
                            BackupName = FormBackupName.Trim(),
                            Color = FormColor
                        };

        // Add to list without persisting — user must click Save to persist
        FilteredConnections.Add(clone);
        SelectedConnection = clone;
    }

    /// <summary>
    /// Exports the selected connection using the user's default format. A stored preference can name a
    /// format this connection cannot use (an id from an older install, a removed plugin, a hand-edited
    /// settings file), so it is honoured only when the connection supports it — the dialog filters the
    /// same way, and the first supported format is the only answer that cannot throw.
    /// </summary>
    private string ExportSelectedAsDefault()
    {
        var dbConnection = BuildDatabaseConnectionFromForm();
        var supported = _exportService.GetSupportedFormats(dbConnection);
        var configured = _settingsService?.Load().DefaultClipboardFormatId;
        var engineDefault = _connectionStringService.GetDefaultFormatId(FormConnectionType);

        var formatId =
            supported.FirstOrDefault(f => MatchesFormatId(f.Id, configured))?.Id
            ?? supported.FirstOrDefault(f => MatchesFormatId(f.Id, engineDefault))?.Id
            ?? supported.FirstOrDefault()?.Id
            ?? throw new InvalidOperationException("No connection-text format is installed for this connection.");

        return _exportService.Export(dbConnection, formatId);
    }

    private static bool MatchesFormatId(string id, string? candidate) =>
        !string.IsNullOrWhiteSpace(candidate) && string.Equals(id, candidate, StringComparison.OrdinalIgnoreCase);

    [RelayCommand(CanExecute = nameof(CanUseConnectionText))]
    private void ExportToClipboard()
    {
        if (SelectedConnection is null) return;
        System.Windows.Clipboard.SetText(ExportSelectedAsDefault());
    }

    private sealed class GroupBackupItem
    {
        public string? Color { get; set; }

        public string DestinationConnectionId { get; set; } = string.Empty;

        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Notes { get; set; } = string.Empty;

        public string SourceConnectionId { get; set; } = string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanUseConnectionText))]
    private void ImportFromClipboard()
    {
        ImportFromText(System.Windows.Clipboard.GetText());
    }

    private static bool IsPortValid(string portValue)
    {
        if (string.IsNullOrWhiteSpace(portValue))
            return false;

        if (!int.TryParse(portValue, out var port))
            return false;

        return port >= 1 && port <= 65535;
    }

    // ── Private helpers ─────────────────────────────────────────────────────────

    private void LoadConnectionIntoForm(SavedConnection c)
    {
        _editingConnectionId = c.Id;
        IsEditingConnection = true;
        FormName = c.Name;
        FormHost = c.Host;
        FormDatabaseName = c.DatabaseName;
        FormUsername = c.Username;
        FormPassword = c.Password;

        // Set ConnectionType via backing field to avoid triggering
        // OnFormConnectionTypeChanged which would overwrite Port and SslMode.
#pragma warning disable MVVMTK0034 // Intentional: bypass generated property to avoid side effect
        _formConnectionType = c.ConnectionType;
#pragma warning restore MVVMTK0034
        OnPropertyChanged(nameof(FormConnectionType));

        // The TLS choices follow the platform the form now shows, not the one it was built with.
        SslModeValues = _connectionStringService.GetSecurityOptions(FormConnectionType);
        OnPropertyChanged(nameof(SslModeValues));

        // Now safely set Port and SslMode without being overwritten.
        FormPort = c.Port;
        FormSslMode = c.SslMode;

        FormNotes = c.Notes;
        FormBackupName = c.BackupName;
        FormColor = c.Color;
        TestResult = string.Empty;
        PortValidationError = string.Empty;
    }

    // ── Groups private helpers ──────────────────────────────────────────────────

    private void LoadGroupIntoForm(ConnectionGroup group)
    {
        _editingGroupId = group.Id;
        IsEditingGroup = true;
        GroupFormName = group.Name;
        GroupFormSourceConnection =
            AvailableConnections.FirstOrDefault(c => c.Id == group.SourceConnectionId);
        GroupFormDestinationConnection =
            AvailableConnections.FirstOrDefault(c => c.Id == group.DestinationConnectionId);
        GroupFormNotes = group.Notes;
        GroupFormColor = group.Color;
        GroupValidationError = null;
    }

    // ── Import/Export mapping helpers ─────────────────────────────────────────

    /// <summary>
    /// Infers the platform stable id from the host using
    /// detection.hostPatterns defined in .platform files.
    /// Returns null when no platform matches (base engine).
    /// </summary>
    private string? DetectConnectionType(string host) =>
        _platformService.DetectPlatformId(host);

    private SavedConnection MapToSavedConnection(DatabaseConnection dc)
    {
        return new SavedConnection
                   {
                       Id = Guid.NewGuid().ToString("N"),
                       Name = string.IsNullOrEmpty(dc.Name) ? $"{dc.Host}/{dc.Database}" : dc.Name,
                       Host = dc.Host,
                       Port = dc.Port.ToString(),
                       DatabaseName = dc.Database,
                       Username = dc.Username,
                       Password = dc.Password ?? string.Empty,
                       SslMode = dc.SslMode.ToString(),
                       ConnectionType = DetectConnectionType(dc.Host)
                   };
    }

    // ── Connection commands ──────────────────────────────────────────────────────

    [RelayCommand]
    private void NewConnection()
    {
        _editingConnectionId = null;
        IsEditingConnection = false;
        FormName = string.Empty;
        FormHost = "localhost";
        var newDefaults = _platformService.GetConnectionDefaults(ConnectionTypeValues.FirstOrDefault()?.Id);
        FormPort = newDefaults.Port > 0 ? newDefaults.Port.ToString() : string.Empty;
        FormDatabaseName = string.Empty;
        FormUsername = newDefaults.Username;
        FormPassword = string.Empty;
        FormSslMode = newDefaults.SslMode;
        FormConnectionType = ConnectionTypeValues.FirstOrDefault()?.Id;
        FormNotes = string.Empty;
        FormBackupName = string.Empty;
        FormColor = null;
        TestResult = string.Empty;
        PortValidationError = string.Empty;
        SelectedConnection = null;
    }

    // ── Group commands ───────────────────────────────────────────────────────────

    [RelayCommand]
    private void NewGroup()
    {
        _editingGroupId = null;
        IsEditingGroup = false;
        GroupFormName = string.Empty;
        GroupFormSourceConnection = null;
        GroupFormDestinationConnection = null;
        GroupFormNotes = string.Empty;
        GroupFormColor = null;
        GroupValidationError = null;
        SelectedGroup = null;
    }

    partial void OnConnectionSearchTextChanged(string value)
    {
        RefreshFilteredConnections();
    }

    private void OnConnectionStoreChanged()
    {
        RefreshFilteredConnections();
        RefreshAvailableConnections();

        // If a connection was deleted, clear group form dropdowns referencing it
        if (GroupFormSourceConnection != null &&
            !AvailableConnections.Any(c => c.Id == GroupFormSourceConnection.Id))
        {
            GroupFormSourceConnection = null;
        }

        if (GroupFormDestinationConnection != null &&
            !AvailableConnections.Any(c => c.Id == GroupFormDestinationConnection.Id))
        {
            GroupFormDestinationConnection = null;
        }
    }

    partial void OnFormConnectionTypeChanged(string? value)
    {
        // The TLS list follows the platform: another platform may belong to another engine.
        SslModeValues = _connectionStringService.GetSecurityOptions(value);
        OnPropertyChanged(nameof(SslModeValues));

        // Unconditionally overwrite Port and SslMode per requirements 4.3
        var defaults = _platformService.GetConnectionDefaults(value);
        FormPort = defaults.Port > 0 ? defaults.Port.ToString() : string.Empty;
        FormSslMode = defaults.SslMode;
    }

    partial void OnFormPortChanged(string value)
    {
        ValidatePort(value);
    }

    partial void OnGroupSearchTextChanged(string value)
    {
        RefreshFilteredGroups();
    }

    private void OnGroupStoreChanged()
    {
        RefreshFilteredGroups();
    }

    partial void OnSelectedConnectionChanged(SavedConnection? oldValue, SavedConnection? newValue)
    {
        if (oldValue != null)
            oldValue.IsItemSelected = false;
        if (newValue != null)
        {
            newValue.IsItemSelected = true;
            LoadConnectionIntoForm(newValue);
        }
    }

    partial void OnSelectedDiscoveredDatabaseChanged(string? value)
    {
        if (value != null)
        {
            FormDatabaseName = value;
            IsBrowsingDatabases = false;
        }
    }

    partial void OnSelectedGroupChanged(ConnectionGroup? value)
    {
        if (value != null)
            LoadGroupIntoForm(value);
    }

    partial void OnSelectedTabIndexChanged(int value)
    {
        s_lastTabIndex = value;

        // Auto-select first group when Groups tab becomes active
        if (value == 1 && FilteredGroups.Count > 0 && SelectedGroup is null)
            SelectedGroup = FilteredGroups[0];
    }

    /// <summary>
    /// Whether connection text can be exchanged. Reading or writing one is the syntax role's work
    /// and there is no syntax without an installed engine, so all three export entries and all
    /// three import entries share this gate. Every other command that touches a saved connection
    /// works without one.
    /// </summary>
    public bool CanUseConnectionText => _platformService.HasInstalledEngine;

    [RelayCommand(CanExecute = nameof(CanUseConnectionText))]
    private void OpenExportDialog()
    {
        if (SelectedConnection is null) return;

        var dbConnection = BuildDatabaseConnectionFromForm();
        var defaultFormatId = _settingsService?.Load().DefaultClipboardFormatId;
        var vm = new ExportConnectionViewModel(_exportService, dbConnection, defaultFormatId);

        var dialog = new ExportConnectionDialog(vm)
                         {
                             Owner = System.Windows.Application.Current.MainWindow
                         };

        if (dialog.ShowDialog() == true && vm.Confirmed && vm.ExportedString is not null)
        {
            // Persist the new default format if the user checked the box
            if (vm.SetAsDefault && vm.SelectedFormat is not null && _settingsService is not null)
            {
                var settings = _settingsService.Load();
                settings.DefaultClipboardFormatId = vm.SelectedFormat.Id;
                _settingsService.Save(settings);
            }

            if (vm.OutputMode == EExportOutputMode.Clipboard)
                System.Windows.Clipboard.SetText(vm.ExportedString);
            else if (!string.IsNullOrEmpty(vm.FilePath))
                _files.WriteAllText(vm.FilePath, vm.ExportedString);
        }
    }

    // ── Import / Export commands ──────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanUseConnectionText))]
    private void OpenImportDialog()
    {
        var vm = new ImportConnectionViewModel(_importService);

        // Populate "Import as" options with existing connection names
        foreach (var conn in _connectionStore.GetAll())
            vm.ImportAsOptions.Add(conn.Name);

        var dialog = new ImportConnectionDialog(vm)
                         {
                             Owner = System.Windows.Application.Current.MainWindow
                         };

        if (dialog.ShowDialog() == true && vm.Confirmed && vm.Preview?.Connection is not null)
        {
            var imported = vm.Preview.Connection;
            var saved = MapToSavedConnection(imported);

            // If importing as existing connection, find and update
            if (vm.SelectedImportAs != ImportConnectionViewModel.NewConnectionOption)
            {
                var existing = _connectionStore.GetAll()
                    .FirstOrDefault(c => c.Name == vm.SelectedImportAs);
                if (existing != null)
                    saved.Id = existing.Id;
            }

            _connectionStore.Save(saved);
            SelectedConnection = FilteredConnections.FirstOrDefault(c => c.Id == saved.Id);
        }
    }

    [RelayCommand]
    private void PickConnectionColor()
    {
        var vm = new ColorPickerViewModel { SelectedColor = FormColor };
        var dialog = new ColorPickerDialog(vm)
                         {
                             Owner = System.Windows.Application.Current.MainWindow
                         };
        if (dialog.ShowDialog() != true) return;

        FormColor = vm.SelectedColor;

        // INPC on SavedConnection.Color updates the list dot immediately.
        if (SelectedConnection is not null)
            SelectedConnection.Color = FormColor;
    }

    [RelayCommand]
    private void PickGroupColor()
    {
        var vm = new ColorPickerViewModel { SelectedColor = GroupFormColor };
        var dialog = new ColorPickerDialog(vm)
                         {
                             Owner = System.Windows.Application.Current.MainWindow
                         };
        if (dialog.ShowDialog() != true) return;

        GroupFormColor = vm.SelectedColor;

        // INPC on ConnectionGroup.Color updates the list dot immediately.
        if (SelectedGroup is not null)
            SelectedGroup.Color = GroupFormColor;
    }

    private void RefreshAvailableConnections()
    {
        var all = _connectionStore.GetAll();
        AvailableConnections.Clear();
        foreach (var c in all.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
            AvailableConnections.Add(c);
    }

    private void RefreshFilteredConnections()
    {
        var all = _connectionStore.GetAll();
        var searchText = ConnectionSearchText ?? string.Empty;

        var filtered = string.IsNullOrEmpty(searchText)
                           ? all.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                           : all.Where(c => c.Name.Contains(
                                   searchText,
                                   StringComparison.OrdinalIgnoreCase))
                               .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase);

        FilteredConnections.Clear();
        foreach (var c in filtered)
            FilteredConnections.Add(c);
    }

    private void RefreshFilteredGroups()
    {
        var all = _groupStore.GetAll();
        var searchText = GroupSearchText ?? string.Empty;

        var filtered = string.IsNullOrEmpty(searchText)
                           ? all.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                           : all.Where(g => g.Name.Contains(
                                   searchText,
                                   StringComparison.OrdinalIgnoreCase))
                               .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase);

        FilteredGroups.Clear();
        foreach (var g in filtered)
            FilteredGroups.Add(g);
    }

    [RelayCommand]
    private void SaveConnection()
    {
        // Validate port before saving
        if (!IsPortValid(FormPort))
        {
            ValidatePort(FormPort);
            return;
        }

        // Auto-generate name if empty
        if (string.IsNullOrWhiteSpace(FormName))
            FormName = $"{FormHost.Trim()}/{FormDatabaseName.Trim()}";

        var conn = new SavedConnection
                       {
                           Id = _editingConnectionId ?? Guid.NewGuid().ToString("N"),
                           Name = FormName.Trim(),
                           Host = FormHost.Trim(),
                           Port = FormPort.Trim(),
                           DatabaseName = FormDatabaseName.Trim(),
                           Username = FormUsername.Trim(),
                           Password = FormPassword,
                           SslMode = FormSslMode,
                           ConnectionType = FormConnectionType,
                           Notes = FormNotes.Trim(),
                           BackupName = FormBackupName.Trim(),
                           Color = FormColor
                       };

        _connectionStore.Save(conn);
        SelectedConnection = FilteredConnections.FirstOrDefault(c => c.Id == conn.Id);
    }

    [RelayCommand]
    private void SaveGroup()
    {
        // Validate: both source and destination required
        if (GroupFormSourceConnection is null || GroupFormDestinationConnection is null)
        {
            GroupValidationError = "Both source and destination connections are required.";
            return;
        }

        GroupValidationError = null;

        // Auto-generate name if empty
        if (string.IsNullOrWhiteSpace(GroupFormName))
        {
            var srcName = GroupFormSourceConnection.Name;
            var dstName = GroupFormDestinationConnection.Name;
            GroupFormName = $"{srcName} → {dstName}";
        }

        var group = new ConnectionGroup
                        {
                            Id = _editingGroupId ?? Guid.NewGuid().ToString("N"),
                            Name = GroupFormName.Trim(),
                            SourceConnectionId = GroupFormSourceConnection.Id,
                            DestinationConnectionId = GroupFormDestinationConnection.Id,
                            Notes = GroupFormNotes.Trim(),
                            Color = GroupFormColor
                        };

        _groupStore.Save(group);
        SelectedGroup = FilteredGroups.FirstOrDefault(g => g.Id == group.Id);
    }

    [RelayCommand]
    private async Task TestConnectionAsync(CancellationToken ct)
    {
        TestResult = "Testing...";
        try
        {
            var port = int.TryParse(FormPort, out var p) ? p : _platformService.GetConnectionDefaults(FormConnectionType).Port;
            var info = new ConnectionInfo(
                FormHost,
                port,
                FormDatabaseName,
                FormUsername,
                FormPassword,
                FormSslMode);
            var version = await _serverAdmin.TestConnectionAsync(info, ct);
            TestResult = version != null
                             ? $"OK — {_serverAdmin.GetProviderName(info)} {version}"
                             : "FAILED";
        }
        catch (OperationCanceledException)
        {
            TestResult = "Connection timed out";
        }
        catch (Exception ex)
        {
            TestResult = $"FAILED: {ex.Message}";
        }
    }

    private void ValidatePort(string portValue)
    {
        if (IsPortValid(portValue))
        {
            PortValidationError = string.Empty;
        }
        else
        {
            PortValidationError = "Port must be between 1 and 65535";
        }
    }
}
