using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Em.Editing;
using Em.Ui.Wpf.Controls;
using WpfGrid = System.Windows.Controls.Grid;

namespace Em.Ui.Wpf.Controls;

/// <summary>Base of the MatrixSheet and MatrixWriter editors: a command toolbar or ribbon over an editor surface, file opening with a waiter, viewer mode and keyboard shortcuts.</summary>
public abstract class EditorControl : ContentControl, IDisposable, IToolbarState
{
    /// <summary>Identifies the <see cref="Mode"/> dependency property.</summary>
    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(nameof(Mode), typeof(EditorMode),
        typeof(EditorControl), new PropertyMetadata(EditorMode.Full, ModeUpdated), value => value is EditorMode.Full or EditorMode.Viewer);
    /// <summary>Identifies the <see cref="ToolbarStyle"/> dependency property.</summary>
    public static readonly DependencyProperty ToolbarStyleProperty = DependencyProperty.Register(nameof(ToolbarStyle), typeof(ToolbarStyle),
        typeof(EditorControl), new PropertyMetadata(ToolbarStyle.Compact, ToolbarUpdated), value => value is ToolbarStyle.Compact or ToolbarStyle.Ribbon);
    /// <summary>Identifies the <see cref="ShowToolbar"/> dependency property.</summary>
    public static readonly DependencyProperty ShowToolbarProperty = DependencyProperty.Register(nameof(ShowToolbar), typeof(bool),
        typeof(EditorControl), new PropertyMetadata(true, ToolbarUpdated));
    /// <summary>Identifies the <see cref="AllowOpen"/> dependency property.</summary>
    public static readonly DependencyProperty AllowOpenProperty = DependencyProperty.Register(nameof(AllowOpen), typeof(bool),
        typeof(EditorControl), new PropertyMetadata(true, ToolbarUpdated));
    /// <summary>Identifies the <see cref="Source"/> dependency property.</summary>
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(string),
        typeof(EditorControl), new PropertyMetadata(null, SourceChanged));
    private static readonly DependencyPropertyKey HasChangesPropertyKey = DependencyProperty.RegisterReadOnly(nameof(HasChanges), typeof(bool),
        typeof(EditorControl), new PropertyMetadata(false));
    /// <summary>Identifies the read-only <see cref="HasChanges"/> dependency property.</summary>
    public static readonly DependencyProperty HasChangesProperty = HasChangesPropertyKey.DependencyProperty;

    private EditorToolbar? toolbar;
    private CancellationTokenSource? openRequest;
    private Control? waiter;
    private DockPanel? editorLayout;
    private bool initialized;
    private bool disposed;
    private bool sourcePending;
    private bool saving;
    internal bool RenderOffscreen { get; set; }

    /// <summary>Initializes the editor; the surface is built when the control is first loaded and visible.</summary>
    protected EditorControl()
    {
        Focusable = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        Loaded += (_, _) => Activate();
        IsVisibleChanged += (_, _) => Activate();
    }

    /// <summary>Gets or sets whether the document can be edited or only viewed.</summary>
    public EditorMode Mode { get => (EditorMode)GetValue(ModeProperty); set => SetValue(ModeProperty, value); }
    /// <summary>Gets or sets whether commands are shown as a compact toolbar or a ribbon.</summary>
    public ToolbarStyle ToolbarStyle { get => (ToolbarStyle)GetValue(ToolbarStyleProperty); set => SetValue(ToolbarStyleProperty, value); }
    /// <summary>Gets or sets whether the toolbar or ribbon is shown.</summary>
    public bool ShowToolbar { get => (bool)GetValue(ShowToolbarProperty); set => SetValue(ShowToolbarProperty, value); }
    /// <summary>Gets or sets whether the Open command is offered.</summary>
    public bool AllowOpen { get => (bool)GetValue(AllowOpenProperty); set => SetValue(AllowOpenProperty, value); }
    /// <summary>Gets or sets the path of a file to open. The file is read in the background when the editor becomes visible.</summary>
    public string? Source { get => (string?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    /// <summary>Gets the number of open attempts through <see cref="Source"/> or <see cref="OpenAsync"/>.</summary>
    public int OpenCount { get; private set; }
    /// <summary>Gets the error of the last open attempt, or null when it succeeded.</summary>
    public Exception? OpenError { get; private set; }
    /// <summary>
    /// Gets whether the document changed in full mode since it was loaded, opened or last saved to its own document format
    /// through <see cref="SaveAsync"/>. A host binds to it to enable its own Save action or to warn before closing.
    /// </summary>
    public bool HasChanges { get => (bool)GetValue(HasChangesProperty); private set => SetValue(HasChangesPropertyKey, value); }
    /// <summary>Gets whether a save through <see cref="SaveAsync"/> is in progress.</summary>
    public bool IsSaving => saving;
    /// <summary>Gets the warnings reported by the last successful open.</summary>
    public IReadOnlyList<string> OpenWarnings { get; private set; } = [];
    /// <summary>Gets the toolbar style in effect after the toolbar adapts to the available width.</summary>
    public ToolbarStyle EffectiveToolbarStyle => toolbar?.EffectiveStyle ?? ToolbarStyle;
    /// <summary>Gets the commands of the catalog that the current mode allows.</summary>
    public IReadOnlyList<EditorCommand> AvailableCommands => Catalog.Where(command =>
        command.IsAvailable(Mode) && (AllowOpen || command.Id != "open")).ToArray();

    /// <summary>Occurs when <see cref="Mode"/> changes.</summary>
    public event EventHandler? ModeChanged;
    /// <summary>Occurs after the document changes in full mode.</summary>
    public event EventHandler? DocumentChanged;
    /// <summary>Occurs when opening <see cref="Source"/> or a stream through <see cref="OpenAsync"/> finishes, whether it succeeded or failed.</summary>
    public event EventHandler? OpenCompleted;
    /// <summary>
    /// Occurs when the user runs the Save or Export command, before the built-in save dialog is shown. A host that keeps
    /// the document somewhere other than a local file, such as an attachment store, sets
    /// <see cref="EditorSaveRequestedEventArgs.Handled"/> and writes the document with <see cref="SaveAsync"/> instead.
    /// </summary>
    public event EventHandler<EditorSaveRequestedEventArgs>? SaveRequested;

    /// <summary>Gets the command catalog of the editor.</summary>
    protected abstract IReadOnlyList<EditorCommand> Catalog { get; }
    /// <summary>Builds the editor surface placed below the toolbar.</summary>
    /// <returns>The editor surface.</returns>
    protected abstract UIElement BuildEditor();
    /// <summary>Applies a new editor mode to the underlying session.</summary>
    /// <param name="mode">The new mode.</param>
    protected abstract void ApplyMode(EditorMode mode);
    /// <summary>Checks whether a command can run in the current state.</summary>
    /// <param name="id">The command identifier.</param>
    /// <returns>True when the command is enabled.</returns>
    protected abstract bool IsCommandEnabled(string id);
    /// <summary>Runs a command.</summary>
    /// <param name="id">The command identifier.</param>
    protected abstract void RunCommand(string id);
    /// <summary>Reads a document file on a background thread.</summary>
    /// <param name="path">The file path.</param>
    /// <param name="stream">The open file stream.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The document and any warnings.</returns>
    protected abstract (object Document, IReadOnlyList<string> Warnings) ReadFile(string path, Stream stream, CancellationToken cancellation);
    /// <summary>Writes the current document to a stream in the format chosen by the extension of the file name.</summary>
    /// <param name="fileName">The file name or path; its extension is one of <see cref="SaveExtensions"/>.</param>
    /// <param name="stream">The writable destination stream, which must stay open.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>A task that completes when the document has been written.</returns>
    protected abstract Task WriteDocumentAsync(string fileName, Stream stream, CancellationToken cancellation);
    /// <summary>Checks whether a format is the editor's own document format, which keeps the whole document.</summary>
    /// <param name="extension">The file extension, including the leading dot.</param>
    /// <returns>True when a save to this format clears <see cref="HasChanges"/>.</returns>
    protected abstract bool IsDocumentFormat(string extension);
    /// <summary>Commits an in-place edit that is still open, so <see cref="SaveAsync"/> writes what the user sees.</summary>
    protected virtual void CommitPendingEdit() { }
    /// <summary>Installs a document read by <see cref="ReadFile"/> on the UI thread.</summary>
    /// <param name="document">The document.</param>
    protected abstract void InstallDocument(object document);
    /// <summary>Gets whether the editor surface handles text keys itself, so command shortcuts do not intercept them.</summary>
    protected virtual bool HandlesTextEditing => false;
    /// <summary>Gets the contextual toolbar tab to show for the current selection, or null for none.</summary>
    protected virtual string? ContextualToolbarTab => null;
    private protected virtual IReadOnlyList<RibbonTabLayout> RibbonTabs => [];
    private protected virtual bool IsCommandToggled(string id) => false;
    private protected virtual string? ToolbarValue(string id) => null;
    private protected virtual IReadOnlyList<(string Label, string Value)> ToolbarChoices(string id) => [];
    private protected virtual void ApplyToolbarValue(string id, string value) { }

    IReadOnlyList<RibbonTabLayout> IToolbarState.RibbonTabs => RibbonTabs;
    bool IToolbarState.IsToggled(string id) => !disposed && IsCommandToggled(id);
    string? IToolbarState.Value(string id) => disposed ? null : ToolbarValue(id);
    IReadOnlyList<(string Label, string Value)> IToolbarState.Choices(string id) => ToolbarChoices(id);
    void IToolbarState.Apply(string id, string value)
    {
        if (disposed || openRequest is not null || saving)
            return;
        ApplyToolbarValue(id, value);
        toolbar?.Refresh();
    }

    internal void InitializeSurface()
    {
        if (initialized || disposed)
            return;
        initialized = true;
        Material.Scope(this);
        var layout = new DockPanel();
        editorLayout = layout;
        Material.Paint(layout, Panel.BackgroundProperty, "Surface");
        toolbar = new(Catalog, id => ExecuteCommand(id), CanExecuteCommand, this);
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(toolbar);
        var content = BuildEditor();
        layout.Children.Add(content);
        waiter = new Control { Style = Material.Style("GridWaiter"), Visibility = Visibility.Collapsed };
        var layer = new WpfGrid();
        layer.Children.Add(layout);
        layer.Children.Add(waiter);
        Content = layer;
        UpdateToolbar();
    }

    /// <summary>Checks whether a command is available and enabled.</summary>
    /// <param name="id">The command identifier.</param>
    /// <returns>True when the command can run.</returns>
    public bool CanExecuteCommand(string id) => !disposed && openRequest is null && !saving &&
        AvailableCommands.Any(command => command.Id == id) && IsCommandEnabled(id);

    /// <summary>Runs a command when it is available and enabled.</summary>
    /// <param name="id">The command identifier.</param>
    /// <returns>True when the command ran.</returns>
    public bool ExecuteCommand(string id)
    {
        if (!CanExecuteCommand(id))
            return false;
        RunCommand(id);
        toolbar?.Refresh();
        return true;
    }

    /// <summary>Refreshes the toolbar and, in full mode, sets <see cref="HasChanges"/> and raises <see cref="DocumentChanged"/>.</summary>
    protected void RaiseDocumentChanged()
    {
        toolbar?.Refresh();
        if (Mode != EditorMode.Full)
            return;
        HasChanges = true;
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Clears <see cref="HasChanges"/> after a new document has been installed.</summary>
    protected void ResetChanges() => HasChanges = false;

    /// <summary>Raises <see cref="SaveRequested"/> for the Save or Export command.</summary>
    /// <param name="export">True for the Export command, false for Save.</param>
    /// <returns>True when a handler took over the save, so the built-in dialog must not be shown.</returns>
    protected bool OnSaveRequested(bool export)
    {
        if (SaveRequested is null)
            return false;
        var args = new EditorSaveRequestedEventArgs(export);
        SaveRequested(this, args);
        return args.Handled;
    }

    /// <summary>Updates the contextual tab and the enabled and toggled state of the toolbar.</summary>
    protected void RefreshToolbar()
    {
        toolbar?.SetContext(ContextualToolbarTab);
        toolbar?.Refresh();
    }
    /// <summary>Creates a context menu with toolbar commands.</summary>
    /// <param name="ids">The identifiers of the commands to include.</param>
    /// <returns>The menu, or null before the toolbar exists.</returns>
    protected ContextMenu? CreateCommandMenu(params string[] ids) => toolbar?.Menu(AvailableCommands.Where(command => ids.Contains(command.Id)));

    /// <summary>Runs the command whose shortcut matches the pressed keys.</summary>
    /// <param name="args">The key event data.</param>
    protected override void OnPreviewKeyDown(KeyEventArgs args)
    {
        base.OnPreviewKeyDown(args);
        if (toolbar?.HandleKey(args) == true)
        {
            args.Handled = true;
            return;
        }
        if (args.Handled || HandlesTextEditing || args.OriginalSource is TextBox)
            return;
        var pressed = args.Key == Key.System ? args.SystemKey : args.Key;
        foreach (var command in AvailableCommands)
        {
            if (command.Shortcut is null || ParseShortcut(command.Shortcut) is not { } gesture)
                continue;
            if (Keyboard.Modifiers == gesture.Modifiers && gesture.Key == pressed && ExecuteCommand(command.Id))
            {
                args.Handled = true;
                return;
            }
        }
    }

    /// <summary>Reads a shortcut as the catalog displays it, such as "Ctrl+Shift+5", "Alt+=" or "Shift+F11".</summary>
    internal static (ModifierKeys Modifiers, Key Key)? ParseShortcut(string text)
    {
        var parts = text.Split('+');
        // "Ctrl++" names the plus key itself.
        if (text.EndsWith("++", StringComparison.Ordinal) || text == "+")
            parts = [.. text[..^1].TrimEnd('+').Split('+', StringSplitOptions.RemoveEmptyEntries), "+"];
        var modifiers = ModifierKeys.None;
        foreach (var part in parts[..^1])
            modifiers |= part switch
            {
                "Ctrl" => ModifierKeys.Control,
                "Shift" => ModifierKeys.Shift,
                "Alt" => ModifierKeys.Alt,
                _ => ModifierKeys.None
            };
        string name = parts[^1];
        Key key;
        if (name.Length == 1 && char.IsAsciiDigit(name[0]))
            key = Key.D0 + (name[0] - '0');
        else if (name is "=" or "+")
            key = Key.OemPlus;
        else if (name == "-")
            key = Key.OemMinus;
        else if (name.Length == 0 || char.IsAsciiDigit(name[0]) || !Enum.TryParse(name, true, out key))
            return null;
        return (modifiers, key);
    }

    private async void Activate()
    {
        if (!IsLoaded || !IsVisible || disposed)
            return;
        InitializeSurface();
        if (!sourcePending || string.IsNullOrWhiteSpace(Source))
            return;
        sourcePending = false;
        var path = Source;
        await OpenCore(path, () => File.OpenRead(path), true, CancellationToken.None);
    }

    /// <summary>
    /// Opens a document from a stream, for content that is not a local file, such as a download. The format is chosen
    /// from the extension of <paramref name="fileName"/>, the same way as a file opened through <see cref="Source"/>. The
    /// stream is read on a background thread while the waiter is shown and is not closed; a stream that cannot seek is
    /// buffered by the reader. The result is reported through <see cref="OpenError"/>, <see cref="OpenWarnings"/> and
    /// <see cref="OpenCompleted"/>, as for <see cref="Source"/>. A later open, a change of <see cref="Source"/> or
    /// <see cref="Dispose"/> cancels a pending one.
    /// </summary>
    /// <param name="stream">The readable stream with the document content.</param>
    /// <param name="fileName">The file name or path whose extension selects the format.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>True when the document was opened and shown; false when it failed or was cancelled.</returns>
    /// <exception cref="NotSupportedException">The extension of <paramref name="fileName"/> is not a format this editor opens.</exception>
    public Task<bool> OpenAsync(Stream stream, string fileName, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (!stream.CanRead)
            throw new ArgumentException("The stream must be readable.", nameof(stream));
        if (!OpenExtensions.Contains(Path.GetExtension(fileName), StringComparer.OrdinalIgnoreCase))
            throw new NotSupportedException($"The file type of '{Path.GetFileName(fileName)}' cannot be opened by this editor.");
        ObjectDisposedException.ThrowIf(disposed, this);
        sourcePending = false;
        InitializeSurface();
        return OpenCore(fileName, () => stream, false, cancellation);
    }

    /// <summary>Gets the file extensions, including the leading dot, that this editor opens through <see cref="Source"/> or <see cref="OpenAsync"/>.</summary>
    public abstract IReadOnlyList<string> OpenExtensions { get; }

    /// <summary>Gets the file extensions, including the leading dot, that this editor writes through <see cref="SaveAsync"/>.</summary>
    public abstract IReadOnlyList<string> SaveExtensions { get; }

    /// <summary>
    /// Writes the current document to a stream, for a host that keeps the document somewhere other than a local file,
    /// such as an attachment store. The format is chosen from the extension of <paramref name="fileName"/>, one of
    /// <see cref="SaveExtensions"/>. In full mode an in-place edit that is still open is committed first. Commands and
    /// editing are held behind the waiter until the write finishes. The stream is flushed but not closed, and it does
    /// not need to seek. A save to the editor's own document format clears <see cref="HasChanges"/>; an export format
    /// such as PDF or CSV leaves it unchanged. Write errors are thrown to the caller.
    /// </summary>
    /// <param name="stream">The writable destination stream.</param>
    /// <param name="fileName">The file name or path whose extension selects the format.</param>
    /// <param name="cancellation">Cancels the write; the stream may then hold partial content.</param>
    /// <returns>A task that completes when the document has been written.</returns>
    /// <exception cref="NotSupportedException">The extension of <paramref name="fileName"/> is not a format this editor writes.</exception>
    /// <exception cref="InvalidOperationException">A document is being opened or another save is in progress.</exception>
    public Task SaveAsync(Stream stream, string fileName, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (!stream.CanWrite)
            throw new ArgumentException("The stream must be writable.", nameof(stream));
        string extension = Path.GetExtension(fileName);
        if (!SaveExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new NotSupportedException($"The file type of '{Path.GetFileName(fileName)}' cannot be saved by this editor.");
        ObjectDisposedException.ThrowIf(disposed, this);
        if (openRequest is not null || saving)
            throw new InvalidOperationException("The document cannot be saved while it is being opened or saved.");
        cancellation.ThrowIfCancellationRequested();
        return SaveCore(stream, fileName, extension, cancellation);
    }

    private async Task SaveCore(Stream stream, string fileName, string extension, CancellationToken cancellation)
    {
        if (Mode == EditorMode.Full)
            CommitPendingEdit();
        saving = true;
        if (waiter is not null)
            waiter.Visibility = Visibility.Visible;
        if (editorLayout is not null)
            editorLayout.IsEnabled = false;
        RefreshToolbar();
        try
        {
            await WriteDocumentAsync(fileName, stream, cancellation);
            await stream.FlushAsync(cancellation);
            if (IsDocumentFormat(extension))
                HasChanges = false;
        }
        finally
        {
            saving = false;
            if (waiter is not null)
                waiter.Visibility = Visibility.Collapsed;
            if (editorLayout is not null)
                editorLayout.IsEnabled = true;
            RefreshToolbar();
        }
    }

    private async Task<bool> OpenCore(string path, Func<Stream> open, bool ownsStream, CancellationToken cancellation)
    {
        openRequest?.Cancel();
        var request = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        openRequest = request;
        var token = request.Token;
        bool opened = false;
        OpenError = null;
        OpenWarnings = [];
        OpenCount++;
        waiter!.Visibility = Visibility.Visible;
        editorLayout!.IsEnabled = false;
        RefreshToolbar();
        try
        {
            var loaded = await Task.Run(() =>
            {
                var stream = open();
                try
                {
                    return ReadFile(path, stream, token);
                }
                finally
                {
                    if (ownsStream)
                        stream.Dispose();
                }
            }, token);
            if (!request.IsCancellationRequested && !disposed)
            {
                InstallDocument(loaded.Document);
                ResetChanges();
                OpenWarnings = loaded.Warnings;
                opened = true;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or
            ArgumentException or System.Xml.XmlException)
        {
            if (!request.IsCancellationRequested)
                OpenError = error;
        }
        finally
        {
            if (ReferenceEquals(openRequest, request))
            {
                openRequest = null;
                waiter.Visibility = Visibility.Collapsed;
                editorLayout!.IsEnabled = true;
                RefreshToolbar();
                if (!disposed)
                    OpenCompleted?.Invoke(this, EventArgs.Empty);
            }
            request.Dispose();
        }
        return opened;
    }

    private static void SourceChanged(DependencyObject source, DependencyPropertyChangedEventArgs _)
    {
        var control = (EditorControl)source;
        control.openRequest?.Cancel();
        control.sourcePending = !string.IsNullOrWhiteSpace(control.Source);
        control.Activate();
    }

    private static void ModeUpdated(DependencyObject source, DependencyPropertyChangedEventArgs args)
    {
        var control = (EditorControl)source;
        control.ApplyMode((EditorMode)args.NewValue);
        control.UpdateToolbar();
        control.ModeChanged?.Invoke(control, EventArgs.Empty);
    }

    private static void ToolbarUpdated(DependencyObject source, DependencyPropertyChangedEventArgs _) =>
        ((EditorControl)source).UpdateToolbar();

    private void UpdateToolbar()
    {
        toolbar?.SetContext(ContextualToolbarTab);
        toolbar?.Configure(Mode, ToolbarStyle, ShowToolbar, AllowOpen);
    }

    /// <summary>Cancels a pending file open and stops command handling.</summary>
    public virtual void Dispose()
    {
        disposed = true;
        openRequest?.Cancel();
    }
}
