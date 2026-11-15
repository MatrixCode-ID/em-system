namespace Em.Ui.Wpf.Controls;

/// <summary>Provides data for <see cref="EditorControl.SaveRequested"/>, raised when the user runs Save or Export.</summary>
/// <param name="isExport">True for the Export command, false for Save.</param>
public sealed class EditorSaveRequestedEventArgs(bool isExport) : EventArgs
{
    /// <summary>Gets whether the user ran Export, which also offers export formats such as PDF, rather than Save.</summary>
    public bool IsExport { get; } = isExport;

    /// <summary>Gets or sets whether a handler took over the save. When true, the built-in save dialog is not shown.</summary>
    public bool Handled { get; set; }
}
