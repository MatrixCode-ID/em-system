using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Em.Ui.Wpf.Controls;
using Em.Controls.Write.IO;
using Em.Controls.Write.Model;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixWriter
{
    /// <summary>Identifies the <see cref="RtfText"/> dependency property.</summary>
    public static readonly DependencyProperty RtfTextProperty = DependencyProperty.Register(nameof(RtfText), typeof(string),
        typeof(MatrixWriter), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, RtfTextChanged));

    private DispatcherTimer? rtfTimer;
    private string? rtfPushed;
    private bool rtfUpdating;

    /// <summary>
    /// Gets or sets the document as Rich Text Format text, for hosts that store RTF (two-way by default). A new value
    /// loads the document, clears the undo history and <see cref="EditorControl.HasChanges"/>; null or empty text
    /// loads an empty document. Edits are written back after 300 ms without changes and when the editor loses keyboard
    /// focus; <see cref="FlushRtfText"/> writes at once. Only content RTF can hold is kept (see
    /// <see cref="WriteFiles.WriteRtf(WriteDocument, CancellationToken)"/>). Use <see cref="EditorControl.Mode"/>
    /// <c>Viewer</c> for read-only content.
    /// </summary>
    public string? RtfText
    {
        get => (string?)GetValue(RtfTextProperty);
        set => SetValue(RtfTextProperty, value);
    }

    /// <summary>Gets the warnings of the last <see cref="RtfText"/> read: content that was skipped.</summary>
    public IReadOnlyList<string> RtfWarnings { get; private set; } = [];

    /// <summary>Writes pending edits to <see cref="RtfText"/> now. Call it before saving the bound value; safe from any thread.</summary>
    public void FlushRtfText()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(FlushRtfText);
            return;
        }
        if (rtfTimer?.IsEnabled == true)
        {
            rtfTimer.Stop();
            PushRtfText();
        }
    }

    private bool UsesRtfText => BindingOperations.IsDataBound(this, RtfTextProperty) || ReadLocalValue(RtfTextProperty) != DependencyProperty.UnsetValue;

    private static void RtfTextChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var editor = (MatrixWriter)sender;
        if (editor.rtfUpdating)
            return;
        string? text = (string?)args.NewValue;
        if (text is not null && string.Equals(text, editor.rtfPushed, StringComparison.Ordinal))
            return;
        editor.rtfTimer?.Stop();
        editor.rtfPushed = text;
        if (string.IsNullOrEmpty(text))
        {
            editor.RtfWarnings = [];
            editor.LoadDocument(WriteDocument.Create());
            return;
        }
        var result = WriteFiles.ReadRtf(text);
        editor.RtfWarnings = result.Warnings;
        editor.LoadDocument(result.Document);
    }

    private void ScheduleRtfPush()
    {
        if (!UsesRtfText)
            return;
        if (rtfTimer is null)
        {
            rtfTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
            rtfTimer.Tick += (_, _) =>
            {
                rtfTimer.Stop();
                PushRtfText();
            };
        }
        rtfTimer.Stop();
        rtfTimer.Start();
    }

    private void PushRtfText()
    {
        string text = WriteFiles.WriteRtf(Session.Document);
        rtfPushed = text;
        rtfUpdating = true;
        try
        {
            SetCurrentValue(RtfTextProperty, text);
        }
        finally
        {
            rtfUpdating = false;
        }
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        FlushRtfText();
    }
}
