using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;

namespace Em.Ui.Core
{
   /// <summary>
   /// The platform-neutral state of a <c>MatrixDropDown</c>: the choices, the search, the groups and the selection. The
   /// WPF and MAUI controls show <see cref="Rows"/> and pass user actions on to this class.
   /// </summary>
   /// <remarks>
   /// <para>Every way to read or set the selection (item, value, index, lists, custom value) works on the same state,
   /// so they always agree. The class never drops a selection by itself: an item or value that is not in
   /// <see cref="ItemsSource"/> stays selected, with <see cref="SelectedIndex"/> -1, and is matched again whenever the
   /// choices change.</para>
   /// <para>Use an instance from one thread. A control sets <see cref="Dispatch"/> so that changes of a choice list
   /// raised on another thread reach it on the UI thread.</para>
   /// </remarks>
   public sealed class MatrixDropDownList
   {
      // One selected thing. It is known by its item, by its value, or by both once it has been matched with a row.
      private sealed class Pick
      {
         public object? Item;
         public object? Value;
         public bool ByValue;
         public MatrixDropDownRow? Row;
      }

      private sealed record Snapshot(object[] Items, object?[] Values, string? Custom);

      private static readonly ConcurrentDictionary<(Type Type, string Name), PropertyInfo?> s_properties = new();

      private readonly RowCollection _rows = new();
      private readonly List<MatrixDropDownRow> _entries = [];
      private readonly OrderedDictionary<string, MatrixDropDownRow> _groups = new(StringComparer.Ordinal);
      private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);
      private readonly HashSet<string> _searchCollapsed = new(StringComparer.Ordinal);
      private readonly MatrixDropDownRow _customRow = new(MatrixDropDownRowKind.CustomValue, null, "", null, -1);
      private readonly WeakCollectionListener _sourceListener, _itemsListener, _valuesListener;
      private List<Pick> _picks = [];
      private string? _custom;
      private int _pendingIndex = -1;
      private int _sourceCount;
      private bool _writing;
      private IList? _selectedItems, _selectedValues;

      /// <summary>Creates an empty list without a selection.</summary>
      public MatrixDropDownList() {
         Rows = new ReadOnlyObservableCollection<MatrixDropDownRow>(_rows);
         _sourceListener = new WeakCollectionListener(this, static (list, e) => list.SourceChanged(e));
         _itemsListener = new WeakCollectionListener(this, static (list, _) => list.SelectedListChanged(values: false));
         _valuesListener = new WeakCollectionListener(this, static (list, _) => list.SelectedListChanged(values: true));
      }

      /// <summary>
      /// Moves an action to the thread that owns this list. Returns <c>true</c> when the action was queued there, and
      /// <c>false</c> when the caller already runs on that thread and should continue itself.
      /// </summary>
      public Func<Action, bool>? Dispatch { get; set; }

      /// <summary>Raised once after the selection or the custom value has changed, whatever caused it.</summary>
      public event EventHandler<MatrixDropDownSelectionChangedEventArgs>? SelectionChanged;

      /// <summary>
      /// Raised after anything that a closed field or the group buttons show may have changed, such as
      /// <see cref="DisplayValue"/>, <see cref="HasGroups"/> or <see cref="CanCollapseAll"/>.
      /// </summary>
      public event EventHandler? Updated;

      #region Choices

      /// <summary>The rows to show: items, group headers and the custom value row, in display order.</summary>
      public ReadOnlyObservableCollection<MatrixDropDownRow> Rows { get; }

      /// <summary>
      /// The choices. <c>null</c> entries are skipped. Changes of a source that implements
      /// <see cref="INotifyCollectionChanged"/> are followed; the source does not keep this list alive.
      /// </summary>
      public IEnumerable? ItemsSource {
         get;
         set {
            if (ReferenceEquals(field, value)) return;
            field = value;
            _sourceListener.Attach(value);
            Reload();
         }
      }

      /// <summary>The property with the display text, or a dotted path. Not needed for text, numbers and dates.</summary>
      public string? DisplayMemberPath { get; set { if (field != value) { field = value; Reload(); } } }

      /// <summary>The properties that are searched, separated by commas. Empty searches the display text.</summary>
      public string? SearchMemberPath { get; set { if (field != value) { field = value; RefreshRows(); } } }

      /// <summary>The property with the group name. Empty shows no groups.</summary>
      public string? GroupMemberPath { get; set { if (field != value) { field = value; Reload(); } } }

      /// <summary>The property used as the value of an item. Empty makes the item its own value.</summary>
      public string? SelectedValuePath { get; set { if (field != value) { field = value; Reload(); } } }

      /// <summary>Replaces the built-in matching. Receives the item and the trimmed, non-empty search text.</summary>
      public Func<object, string, bool>? Filter { get; set { field = value; RefreshRows(); } }

      /// <summary>
      /// Whether more than one item can be selected. A custom value is not available then. While this is <c>false</c>,
      /// only the first entry of <see cref="SelectedItems"/> or <see cref="SelectedValues"/> is used.
      /// </summary>
      public bool AllowMultiple {
         get => _allowMultiple;
         set {
            if (_allowMultiple == value) return;
            Change(() => _allowMultiple = value);
            foreach (var row in _entries) row.ShowCheckBox = value;
            RefreshRows();
         }
      }
      private bool _allowMultiple;

      /// <summary>Whether the user may use search text that is not one of the items.</summary>
      public bool AllowCustomValue { get; set { if (field != value) { field = value; RefreshRows(); } } }

      /// <summary>
      /// The text typed in the search box. Every change opens all matching groups again; clearing it brings back the
      /// groups as the user left them.
      /// </summary>
      public string SearchText {
         get;
         set {
            value ??= "";
            if (field == value) return;
            field = value;
            _searchCollapsed.Clear();
            RefreshRows();
         }
      } = "";

      /// <summary>Whether the visible rows contain a group.</summary>
      public bool HasGroups => _rows.Any(row => row.IsGroup);

      /// <summary>Whether a visible group can be collapsed.</summary>
      public bool CanCollapseAll => _rows.Any(row => row is { IsGroup: true, IsExpanded: true });

      /// <summary>Whether a visible group can be expanded.</summary>
      public bool CanExpandAll => _rows.Any(row => row is { IsGroup: true, IsExpanded: false });

      /// <summary>
      /// The row that Enter in the search box chooses: the item whose text is exactly the search text, otherwise the
      /// first row that is not a group. <c>null</c> when nothing matches.
      /// </summary>
      public MatrixDropDownRow? DefaultRow {
         get {
            var text = SearchText.Trim();
            return (text.Length == 0 ? null : _rows.FirstOrDefault(row => row.IsItem && row.Text == text))
               ?? _rows.FirstOrDefault(row => !row.IsGroup);
         }
      }

      /// <summary>Opens or closes one group. During a search this only affects the search result.</summary>
      /// <param name="row">A group row of <see cref="Rows"/>.</param>
      /// <param name="expanded">The wanted state, or <c>null</c> to switch it.</param>
      public void SetExpanded(MatrixDropDownRow row, bool? expanded = null) {
         ArgumentNullException.ThrowIfNull(row);
         if (!row.IsGroup) return;
         var open = expanded ?? !row.IsExpanded;
         if (open == row.IsExpanded) return;
         if (open) ActiveCollapsed.Remove(row.Text); else ActiveCollapsed.Add(row.Text);
         RefreshRows();
      }

      /// <summary>Closes every group. During a search this only affects the search result.</summary>
      public void CollapseAll() {
         foreach (var name in _groups.Keys) ActiveCollapsed.Add(name);
         RefreshRows();
      }

      /// <summary>Opens every group. During a search this only affects the search result.</summary>
      public void ExpandAll() {
         ActiveCollapsed.Clear();
         RefreshRows();
      }

      private HashSet<string> ActiveCollapsed => SearchText.Trim().Length == 0 ? _collapsed : _searchCollapsed;

      #endregion

      #region Selection

      /// <summary>The selected item; with several the first one in the order of <see cref="ItemsSource"/>.</summary>
      public object? SelectedItem {
         get => Ordered().Select(pick => pick.Item).FirstOrDefault(item => item is not null);
         set => Change(() => Replace(value is null ? [] : [new Pick { Item = value }]));
      }

      /// <summary>The value of the selected item. A value without a matching item is kept until one appears.</summary>
      public object? SelectedValue {
         get => Ordered().Select(pick => pick.Value).FirstOrDefault();
         set => Change(() => Replace(value is null ? [] : [new Pick { Value = value, ByValue = true }]));
      }

      /// <summary>
      /// The position of the selected item in <see cref="ItemsSource"/>, or -1. An index set before the choices are
      /// there is applied when they arrive.
      /// </summary>
      public int SelectedIndex {
         get => _pendingIndex >= 0 ? _pendingIndex : Ordered().FirstOrDefault()?.Row?.Index ?? -1;
         set => Change(() => {
            var row = value < 0 ? null : _entries.Find(entry => entry.Index == value);
            if (row is not null) Replace(row);
            else {
               Replace([]);
               if (value >= 0 && _entries.Count == 0) _pendingIndex = value;
            }
         });
      }

      /// <summary>Text used instead of an item. Setting it clears the selected items.</summary>
      public string? CustomValue {
         get => AllowMultiple ? null : _custom;
         set => Change(() => {
            if (string.IsNullOrWhiteSpace(value)) _custom = null;
            else { Replace([]); _custom = value; }
         });
      }

      /// <summary>
      /// The live list of selected items. A list that can be changed is updated in place, and its own changes are
      /// followed; a read-only list is replaced. <c>null</c> until the first selection.
      /// </summary>
      public IList? SelectedItems {
         get => _selectedItems;
         set {
            if (ReferenceEquals(_selectedItems, value)) return;
            _selectedItems = value;
            _itemsListener.Attach(value);
            ReadSelectedList(value, values: false);
         }
      }

      /// <summary>The live list of the values of the selected items; works like <see cref="SelectedItems"/>.</summary>
      public IList? SelectedValues {
         get => _selectedValues;
         set {
            if (ReferenceEquals(_selectedValues, value)) return;
            _selectedValues = value;
            _valuesListener.Attach(value);
            ReadSelectedList(value, values: true);
         }
      }

      /// <summary>
      /// The text of the closed field: the custom value, or the display texts of the selected items in the order of
      /// <see cref="ItemsSource"/>, separated by commas. <c>null</c> when nothing is selected.
      /// </summary>
      public string? DisplayValue {
         get {
            if (CustomValue is { } custom) return custom;
            var texts = Ordered().Where(pick => pick.Item is not null).Select(pick => pick.Row?.Text ?? TextOf(pick.Item!)).ToArray();
            return texts.Length == 0 ? null : string.Join(", ", texts);
         }
      }

      /// <summary>Whether an item, a value or a custom value is selected.</summary>
      public bool HasSelection => CustomValue is not null || _picks.Count > 0;

      /// <summary>Carries out a click on, or Enter in, a row.</summary>
      /// <param name="row">A row of <see cref="Rows"/>.</param>
      /// <returns><c>true</c> when the choice is final and the popup should close.</returns>
      public bool Choose(MatrixDropDownRow row) {
         ArgumentNullException.ThrowIfNull(row);
         switch (row.Kind) {
            case MatrixDropDownRowKind.Group:
               SetExpanded(row);
               return false;
            case MatrixDropDownRowKind.CustomValue:
               CustomValue = row.Text;
               return true;
            default:
               if (!AllowMultiple) {
                  Change(() => Replace(row));
                  return true;
               }
               Change(() => {
                  _pendingIndex = -1;
                  if (_picks.RemoveAll(pick => pick.Row == row) == 0) _picks.Add(PickOf(row));
               });
               return false;
         }
      }

      /// <summary>Removes the selected items and the custom value.</summary>
      public void Clear() => Change(() => Replace([]));

      private void SelectedListChanged(bool values) {
         if (_writing) return;
         // A change from another thread is read again as a whole once it has reached the right one.
         if (Dispatch?.Invoke(() => SelectedListChanged(values)) == true) return;
         ReadSelectedList(values ? _selectedValues : _selectedItems, values);
      }

      private void ReadSelectedList(IList? list, bool values) {
         var source = list?.Cast<object?>().Where(entry => entry is not null).ToArray() ?? [];
         Change(() => Replace(source.Select(entry => values ? new Pick { Value = entry, ByValue = true } : new Pick { Item = entry })), list);
      }

      private void Replace(IEnumerable<Pick> picks) {
         _custom = null;
         _pendingIndex = -1;
         _picks = picks.ToList();
         Match();
      }

      private void Replace(MatrixDropDownRow row) {
         _custom = null;
         _pendingIndex = -1;
         _picks = [PickOf(row)];
      }

      private Pick PickOf(MatrixDropDownRow row) => new() { Item = row.Item, Value = ValueOf(row.Item!), Row = row };

      // The picks in force: all of them, or only the first when a single selection is allowed. Matched items come in
      // the order of the source, items that are not in it follow in the order they were selected.
      private IEnumerable<Pick> Ordered() {
         var ordered = _picks.OrderBy(pick => pick.Row?.Index ?? int.MaxValue);
         return AllowMultiple ? ordered : ordered.Take(1);
      }

      private Snapshot Take() {
         var picks = Ordered().ToArray();
         return new Snapshot(Items(picks), [.. picks.Select(pick => pick.Value)], CustomValue);
      }

      private static object[] Items(IEnumerable<Pick> picks) => [.. picks.Where(pick => pick.Item is not null).Select(pick => pick.Item!)];

      // Every change of the selection runs through here: the state is compared before and after, the live lists are
      // brought up to date, and the event is raised at most once. The lists get every pick, also those a single
      // selection does not use, because markup may set them before AllowMultiple.
      private void Change(Action action, IList? origin = null) {
         var before = Take();
         action();
         var after = Take();
         UpdateSelectedRows();
         _writing = true;
         try {
            if (origin is null || !ReferenceEquals(origin, _selectedItems)) _selectedItems = Write(_selectedItems, Items(_picks), _itemsListener);
            if (origin is null || !ReferenceEquals(origin, _selectedValues))
               _selectedValues = Write(_selectedValues, [.. _picks.Where(pick => pick.Value is not null).Select(pick => pick.Value!)], _valuesListener);
         }
         finally { _writing = false; }
         Updated?.Invoke(this, EventArgs.Empty);
         if (before.Custom == after.Custom && before.Items.SequenceEqual(after.Items) && before.Values.SequenceEqual(after.Values)) return;
         SelectionChanged?.Invoke(this, new MatrixDropDownSelectionChangedEventArgs(
            before.Custom ?? before.Values.FirstOrDefault(), after.Custom ?? after.Values.FirstOrDefault(),
            [.. after.Items.Where(item => !before.Items.Contains(item))], [.. before.Items.Where(item => !after.Items.Contains(item))]));
      }

      private static IList? Write(IList? list, object[] wanted, WeakCollectionListener listener) {
         if (list is null && wanted.Length == 0) return null;
         if (list is not null && list.Count == wanted.Length && wanted.All(list.Contains)) return list;
         if (list is null or { IsReadOnly: true } or { IsFixedSize: true }) {
            list = new ObservableCollection<object>(wanted);
            listener.Attach(list);
            return list;
         }
         for (var i = list.Count - 1; i >= 0; i--) if (!wanted.Contains(list[i])) list.RemoveAt(i);
         foreach (var entry in wanted) if (!list.Contains(entry)) list.Add(entry);
         return list;
      }

      private void UpdateSelectedRows() {
         var selected = Ordered().Where(pick => pick.Row is not null).Select(pick => pick.Row!).ToHashSet();
         foreach (var row in _entries) row.IsSelected = selected.Contains(row);
      }

      // Finds the row of every pick. A pick without a row keeps what it knows, so that it can be matched later.
      private void Match() {
         if (_picks.Count == 0) return;
         var byItem = new Dictionary<object, MatrixDropDownRow>();
         var byValue = new Dictionary<object, MatrixDropDownRow>();
         foreach (var row in _entries) {
            byItem.TryAdd(row.Item!, row);
            if (ValueOf(row.Item!) is { } value) byValue.TryAdd(value, row);
         }
         foreach (var pick in _picks) {
            pick.Row = null;
            if (!pick.ByValue && pick.Item is not null) {
               if (byItem.TryGetValue(pick.Item, out var row)) pick.Row = row;
               pick.Value = ValueOf(pick.Item);
            }
            // The same record is often a new object after a reload; its value still finds it.
            if (pick.Row is null && pick.Value is not null && byValue.TryGetValue(pick.Value, out var match)) pick.Row = match;
            if (pick.Row is not null) pick.Item = pick.Row.Item;
         }
      }

      #endregion

      #region Reading the source

      private void SourceChanged(NotifyCollectionChangedEventArgs e) {
         // On another thread the list may have moved on by the time the action runs, so it is read again as a whole.
         if (Dispatch?.Invoke(Reload) == true) return;
         if (e is { Action: NotifyCollectionChangedAction.Add, NewItems: { } added } && e.NewStartingIndex == _sourceCount) {
            foreach (var item in added) AddEntry(item);
            MatchAgain();
         }
         else Reload();
      }

      private void Reload() {
         _entries.Clear();
         _groups.Clear();
         _sourceCount = 0;
         if (ItemsSource is { } source) foreach (var item in source) AddEntry(item);
         MatchAgain();
      }

      private void MatchAgain() {
         Change(() => {
            if (_pendingIndex >= 0 && _entries.Find(entry => entry.Index == _pendingIndex) is { } row) Replace(row);
            else Match();
         });
         RefreshRows();
      }

      private void AddEntry(object? item) {
         var index = _sourceCount++;
         if (item is null) return;
         var group = string.IsNullOrWhiteSpace(GroupMemberPath) ? null : Text(Read(item, GroupMemberPath));
         if (string.IsNullOrWhiteSpace(group)) group = null;
         else if (!_groups.ContainsKey(group)) _groups.Add(group, new MatrixDropDownRow(MatrixDropDownRowKind.Group, null, group, null, -1));
         _entries.Add(new MatrixDropDownRow(MatrixDropDownRowKind.Item, item, TextOf(item), group, index) { ShowCheckBox = AllowMultiple });
      }

      private void RefreshRows() {
         var term = SearchText.Trim();
         var paths = SearchMemberPath?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [];
         var matches = term.Length == 0 ? _entries : _entries.Where(row => IsMatch(row, term, paths)).ToList();
         var rows = new List<MatrixDropDownRow>(matches.Count + _groups.Count + 1);
         if (AllowCustomValue && !AllowMultiple && term.Length > 0 && !_entries.Exists(row => row.Text == term)) {
            _customRow.Text = term;
            rows.Add(_customRow);
         }
         rows.AddRange(matches.Where(row => row.Group is null));
         if (_groups.Count > 0) {
            var members = matches.Where(row => row.Group is not null).ToLookup(row => row.Group!, StringComparer.Ordinal);
            foreach (var (name, header) in _groups) {
               var items = members[name].ToList();
               if (items.Count == 0) continue;
               header.Count = items.Count;
               header.IsExpanded = !ActiveCollapsed.Contains(name);
               rows.Add(header);
               if (header.IsExpanded) rows.AddRange(items);
            }
         }
         _rows.Update(rows);
         Updated?.Invoke(this, EventArgs.Empty);
      }

      private bool IsMatch(MatrixDropDownRow row, string term, string[] paths) {
         if (Filter is { } filter) return filter(row.Item!, term);
         if (paths.Length == 0) return row.Text.Contains(term, StringComparison.OrdinalIgnoreCase);
         return paths.Any(path => Text(Read(row.Item!, path)).Contains(term, StringComparison.OrdinalIgnoreCase));
      }

      private object? ValueOf(object item) => string.IsNullOrWhiteSpace(SelectedValuePath) ? item : Read(item, SelectedValuePath);

      private string TextOf(object item) => Text(string.IsNullOrWhiteSpace(DisplayMemberPath) ? item : Read(item, DisplayMemberPath));

      // Only values with a meaningful text of their own are written out. An object without a display path stays empty,
      // so its type name never reaches the screen.
      private static string Text(object? value) => value switch {
         null => "",
         string text => text,
         IFormattable or IConvertible => Convert.ToString(value, CultureInfo.CurrentCulture) ?? "",
         _ => ""
      };

      private static object? Read(object item, string path) {
         object? current = item;
         foreach (var name in path.Split('.', StringSplitOptions.TrimEntries)) {
            if (current is null) return null;
            current = s_properties.GetOrAdd((current.GetType(), name), static key => FindProperty(key.Type, key.Name))?.GetValue(current);
         }
         return current;
      }

      // The most derived declaration wins, so a property hidden with "new" is not ambiguous.
      private static PropertyInfo? FindProperty(Type type, string name) {
         for (var level = type; level is not null; level = level.BaseType) {
            if (level.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { CanRead: true } property
                && property.GetIndexParameters().Length == 0) return property;
         }
         return null;
      }

      #endregion

      // The rows on screen. Opening or closing a group only inserts or removes its items, which keeps the scroll
      // position and the focused row; a larger change is announced once.
      private sealed class RowCollection : ObservableCollection<MatrixDropDownRow>
      {
         private const int MaxSteps = 100;

         public void Update(List<MatrixDropDownRow> rows) {
            var start = 0;
            while (start < Count && start < rows.Count && this[start] == rows[start]) start++;
            var end = 0;
            while (end < Count - start && end < rows.Count - start && this[Count - 1 - end] == rows[rows.Count - 1 - end]) end++;
            var remove = Count - start - end;
            var insert = rows.Count - start - end;
            if (remove + insert > MaxSteps) {
               Items.Clear();
               foreach (var row in rows) Items.Add(row);
               OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
               OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
               OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
               return;
            }
            for (var i = 0; i < remove; i++) RemoveAt(start);
            for (var i = 0; i < insert; i++) Insert(start + i, rows[start + i]);
         }
      }

      // Follows a collection that may live longer than the control. The collection only holds the small link object,
      // which lets go of it once the list is gone.
      private sealed class WeakCollectionListener(MatrixDropDownList owner, Action<MatrixDropDownList, NotifyCollectionChangedEventArgs> changed)
      {
         private Link? _link;

         public void Attach(object? source) {
            _link?.Detach();
            _link = source is INotifyCollectionChanged collection ? new Link(collection, owner, changed) : null;
         }

         private sealed class Link
         {
            private readonly INotifyCollectionChanged _source;
            private readonly WeakReference<MatrixDropDownList> _owner;
            private readonly Action<MatrixDropDownList, NotifyCollectionChangedEventArgs> _changed;

            public Link(INotifyCollectionChanged source, MatrixDropDownList owner, Action<MatrixDropDownList, NotifyCollectionChangedEventArgs> changed) {
               _source = source;
               _owner = new WeakReference<MatrixDropDownList>(owner);
               _changed = changed;
               source.CollectionChanged += OnChanged;
            }

            public void Detach() => _source.CollectionChanged -= OnChanged;

            private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e) {
               if (_owner.TryGetTarget(out var owner)) _changed(owner, e);
               else Detach();
            }
         }
      }
   }
}
