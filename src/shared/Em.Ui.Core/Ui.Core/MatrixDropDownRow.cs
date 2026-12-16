using System.ComponentModel;

namespace Em.Ui.Core
{
   /// <summary>What a row of a drop-down stands for.</summary>
   public enum MatrixDropDownRowKind
   {
      /// <summary>One of the choices.</summary>
      Item,

      /// <summary>The header of a group, which opens and closes it.</summary>
      Group,

      /// <summary>The offer to use the search text as a custom value.</summary>
      CustomValue
   }

   /// <summary>
   /// One row of the list of a drop-down. Rows live as long as the choice they stand for, so a control can bind to the
   /// changing properties.
   /// </summary>
   public sealed class MatrixDropDownRow : INotifyPropertyChanged
   {
      internal MatrixDropDownRow(MatrixDropDownRowKind kind, object? item, string text, string? group, int index) {
         Kind = kind;
         Item = item;
         Text = text;
         Group = group;
         Index = index;
      }

      /// <inheritdoc />
      public event PropertyChangedEventHandler? PropertyChanged;

      /// <summary>What the row stands for.</summary>
      public MatrixDropDownRowKind Kind { get; }

      /// <summary>Whether this is one of the choices.</summary>
      public bool IsItem => Kind == MatrixDropDownRowKind.Item;

      /// <summary>Whether this is a group header.</summary>
      public bool IsGroup => Kind == MatrixDropDownRowKind.Group;

      /// <summary>Whether this offers the search text as a custom value.</summary>
      public bool IsCustomValue => Kind == MatrixDropDownRowKind.CustomValue;

      /// <summary>The choice, or <c>null</c> for the other kinds of rows.</summary>
      public object? Item { get; }

      /// <summary>The display text of the choice, the name of the group, or the text of the custom value.</summary>
      public string Text { get; internal set { if (Set(ref field, value)) { Notify(nameof(Text)); Notify(nameof(Caption)); } } }

      /// <summary>The text to show: <see cref="Text"/>, or <c>Use "text"</c> for a custom value.</summary>
      public string Caption => IsCustomValue ? $"Use \"{Text}\"" : Text;

      /// <summary>The group of a choice, or <c>null</c>.</summary>
      public string? Group { get; }

      /// <summary>Whether the row is indented because it belongs to a group.</summary>
      public bool IsIndented => Group is not null;

      /// <summary>The position of the choice in the source, or -1 for the other kinds of rows.</summary>
      public int Index { get; }

      /// <summary>The number of choices a group shows; during a search only those that match.</summary>
      public int Count { get; internal set { if (Set(ref field, value)) Notify(nameof(Count)); } }

      /// <summary>Whether a group is open.</summary>
      public bool IsExpanded { get; internal set { if (Set(ref field, value)) { Notify(nameof(IsExpanded)); Notify(nameof(StateText)); } } } = true;

      /// <summary>Whether the choice is selected.</summary>
      public bool IsSelected { get; internal set { if (Set(ref field, value)) { Notify(nameof(IsSelected)); Notify(nameof(StateText)); } } }

      /// <summary>Whether the choice shows a check box, because more than one can be selected.</summary>
      public bool ShowCheckBox { get; internal set { if (Set(ref field, value)) { Notify(nameof(ShowCheckBox)); Notify(nameof(StateText)); } } }

      /// <summary>The state of the row in words, for assistive technology.</summary>
      public string StateText => Kind switch {
         MatrixDropDownRowKind.Group => IsExpanded ? "Expanded" : "Collapsed",
         MatrixDropDownRowKind.Item when ShowCheckBox => IsSelected ? "Checked" : "Not checked",
         MatrixDropDownRowKind.Item when IsSelected => "Selected",
         _ => ""
      };

      private static bool Set<T>(ref T field, T value) {
         if (EqualityComparer<T>.Default.Equals(field, value)) return false;
         field = value;
         return true;
      }

      private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
   }

   /// <summary>Describes one change of the selection of a drop-down.</summary>
   /// <param name="oldValue">The value or custom value before the change.</param>
   /// <param name="newValue">The value or custom value after the change.</param>
   /// <param name="addedItems">The items that became selected.</param>
   /// <param name="removedItems">The items that are no longer selected.</param>
   public sealed class MatrixDropDownSelectionChangedEventArgs(object? oldValue, object? newValue,
      IReadOnlyList<object> addedItems, IReadOnlyList<object> removedItems) : EventArgs
   {
      /// <summary>The value before the change; with several selected items the first one.</summary>
      public object? OldValue { get; } = oldValue;

      /// <summary>The value after the change; with several selected items the first one.</summary>
      public object? NewValue { get; } = newValue;

      /// <summary>The items that became selected.</summary>
      public IReadOnlyList<object> AddedItems { get; } = addedItems;

      /// <summary>The items that are no longer selected.</summary>
      public IReadOnlyList<object> RemovedItems { get; } = removedItems;
   }
}
