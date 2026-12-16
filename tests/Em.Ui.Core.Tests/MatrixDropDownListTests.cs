using System.Collections.ObjectModel;
using Em.Ui.Core;

namespace Em.Ui.Core.Tests;

public class MatrixDropDownListTests
{
   private sealed class Owner
   {
      public string? Name { get; init; }
   }

   private sealed class Unit(string code, string name, string? group = null)
   {
      public string Code { get; } = code;
      public string Name { get; } = name;
      public string? Group { get; } = group;
      public Owner? Owner { get; init; }
   }

   private static readonly Unit Piece = new("PC", "Piece");
   private static readonly Unit Meter = new("M", "Meter", "Length");
   private static readonly Unit Gram = new("G", "Gram", "Weight");
   private static readonly Unit Centimeter = new("CM", "Centimeter", "Length");
   private static readonly Unit Kilogram = new("KG", "Kilogram", "Weight");

   private static MatrixDropDownList Units(params Unit[] items) => new() {
      DisplayMemberPath = "Name", SelectedValuePath = "Code", GroupMemberPath = "Group",
      ItemsSource = items.Length > 0 ? items : new[] { Meter, Gram, Piece, Centimeter, Kilogram }
   };

   private static MatrixDropDownList Texts(params string[] items) => new() { ItemsSource = items };
   private static string[] Show(MatrixDropDownList list) => [.. list.Rows.Select(row => row.IsGroup ? $"[{row.Text} {row.Count}{(row.IsExpanded ? "" : " closed")}]" : row.Caption)];
   private static MatrixDropDownRow Row(MatrixDropDownList list, string text) => list.Rows.Single(row => row.Text == text);

   [Fact]
   public void SearchContainsTextIgnoresCaseAndOuterSpaces() {
      var list = Texts("Arial", "Calibri", "Cambria");
      list.SearchText = "  BRI ";
      Assert.Equal(["Calibri", "Cambria"], Show(list));
      list.SearchText = "   ";
      Assert.Equal(3, list.Rows.Count);
      list.SearchText = "xyz";
      Assert.Empty(list.Rows); Assert.Null(list.DefaultRow); Assert.False(list.HasGroups);
   }

   [Fact]
   public void SearchUsesSeveralPropertiesIncludingNestedOnes() {
      var list = Units(new Unit("KG", "Kilogram") { Owner = new Owner { Name = "Anna" } }, new Unit("G", "Gram"), new Unit("ANN", "Other"));
      list.SearchMemberPath = "Code, Owner.Name";
      list.SearchText = "ann";
      Assert.Equal(["Kilogram", "Other"], Show(list));
      list.SearchText = "gram";
      Assert.Empty(list.Rows);
   }

   [Fact]
   public void FilterReplacesTheMatchingAndOnlyRunsForText() {
      var calls = new List<string>();
      var list = Texts("Arial", "Calibri");
      list.Filter = (item, text) => { calls.Add(text); return ((string)item).StartsWith(text, StringComparison.Ordinal); };
      Assert.Empty(calls);
      list.SearchText = " C ";
      Assert.Equal(["Calibri"], Show(list)); Assert.All(calls, text => Assert.Equal("C", text));
   }

   [Fact]
   public void GroupsFollowTheSourceAndUngroupedItemsComeFirst() {
      var list = Units();
      Assert.Equal(["Piece", "[Length 2]", "Meter", "Centimeter", "[Weight 2]", "Gram", "Kilogram"], Show(list));
      Assert.False(Row(list, "Piece").IsIndented); Assert.True(Row(list, "Meter").IsIndented);
      Assert.True(list.CanCollapseAll); Assert.False(list.CanExpandAll);
   }

   [Fact]
   public void SearchOpensGroupsForTheMomentAndRestoresThem() {
      var list = Units();
      Assert.False(list.Choose(Row(list, "Length")));
      Assert.Equal(["Piece", "[Length 2 closed]", "[Weight 2]", "Gram", "Kilogram"], Show(list));
      list.SearchText = "meter";
      Assert.Equal(["[Length 2]", "Meter", "Centimeter"], Show(list));
      list.CollapseAll();
      Assert.Equal(["[Length 2 closed]"], Show(list)); Assert.False(list.CanCollapseAll); Assert.True(list.CanExpandAll);
      list.SearchText = "gram";
      Assert.Equal(["[Weight 2]", "Gram", "Kilogram"], Show(list));
      list.SearchText = "";
      Assert.Equal(["Piece", "[Length 2 closed]", "[Weight 2]", "Gram", "Kilogram"], Show(list));
   }

   [Fact]
   public void CollapseAllAndExpandAllAffectEveryGroup() {
      var list = Units();
      list.CollapseAll();
      Assert.Equal(["Piece", "[Length 2 closed]", "[Weight 2 closed]"], Show(list));
      Assert.False(list.CanCollapseAll); Assert.True(list.CanExpandAll);
      list.SetExpanded(Row(list, "Weight"), true);
      Assert.True(list.CanCollapseAll); Assert.True(list.CanExpandAll);
      list.ExpandAll();
      Assert.Equal(7, list.Rows.Count);
   }

   [Fact]
   public void CustomValueRowIsOfferedUnlessTheTextIsAnItem() {
      var list = Texts("Calibri", "Cambria");
      list.SearchText = "ca";
      Assert.Equal(["Calibri", "Cambria"], Show(list));
      list.AllowCustomValue = true;
      Assert.Equal(["Use \"ca\"", "Calibri", "Cambria"], Show(list)); Assert.True(list.DefaultRow!.IsCustomValue);
      list.SearchText = "Calibri";
      Assert.Equal(["Calibri"], Show(list)); Assert.True(list.DefaultRow!.IsItem);
      list.SearchText = " My font ";
      Assert.True(list.Choose(list.Rows[0]));
      Assert.Equal("My font", list.CustomValue); Assert.Equal("My font", list.DisplayValue);
      list.AllowMultiple = true;
      Assert.DoesNotContain(list.Rows, row => row.IsCustomValue); Assert.Null(list.CustomValue);
   }

   [Fact]
   public void ExactTextIsTheDefaultRowBeforeTheFirstMatch() {
      var list = Texts("Grams", "Gram");
      list.SearchText = "Gram";
      Assert.Equal("Gram", list.DefaultRow!.Text);
   }

   [Fact]
   public void ItemAndCustomValueClearEachOther() {
      var list = Units();
      list.SelectedItem = Gram; list.CustomValue = "Stone";
      Assert.Null(list.SelectedItem); Assert.Null(list.SelectedValue); Assert.Equal(-1, list.SelectedIndex); Assert.Equal("Stone", list.DisplayValue);
      list.SelectedIndex = 4;
      Assert.Null(list.CustomValue); Assert.Same(Kilogram, list.SelectedItem); Assert.Equal("KG", list.SelectedValue); Assert.Equal("Kilogram", list.DisplayValue);
      list.CustomValue = null;
      Assert.Same(Kilogram, list.SelectedItem);
   }

   [Fact]
   public void AllWaysToReadTheSelectionAgree() {
      var list = Units();
      list.SelectedValue = "CM";
      Assert.Same(Centimeter, list.SelectedItem); Assert.Equal(3, list.SelectedIndex); Assert.Equal("Centimeter", list.DisplayValue);
      Assert.True(Row(list, "Centimeter").IsSelected);
      list.SelectedItem = Meter;
      Assert.Equal("M", list.SelectedValue); Assert.Equal(0, list.SelectedIndex); Assert.False(Row(list, "Centimeter").IsSelected);
      list.Clear();
      Assert.Null(list.SelectedItem); Assert.Equal(-1, list.SelectedIndex); Assert.Null(list.DisplayValue); Assert.False(list.HasSelection);
   }

   [Fact]
   public void SelectionSetBeforeTheChoicesIsMatchedWhenTheyArrive() {
      var byValue = new MatrixDropDownList { SelectedValue = "KG", SelectedValuePath = "Code", DisplayMemberPath = "Name" };
      Assert.Equal("KG", byValue.SelectedValue); Assert.Null(byValue.SelectedItem); Assert.Null(byValue.DisplayValue); Assert.True(byValue.HasSelection);
      byValue.ItemsSource = new[] { Gram };
      Assert.Equal("KG", byValue.SelectedValue);
      byValue.ItemsSource = new[] { Gram, Kilogram };
      Assert.Same(Kilogram, byValue.SelectedItem); Assert.Equal(1, byValue.SelectedIndex);

      var byIndex = new MatrixDropDownList { SelectedIndex = 1 };
      Assert.Equal(1, byIndex.SelectedIndex);
      byIndex.ItemsSource = new[] { "A", "B" };
      Assert.Equal("B", byIndex.SelectedItem);
   }

   [Fact]
   public void ReloadWithNewObjectsFindsTheSelectionByValue() {
      var list = Units(new Unit("G", "Gram"), new Unit("KG", "Kilogram"));
      list.SelectedIndex = 1;
      var renamed = new Unit("KG", "Kilo");
      list.ItemsSource = new[] { renamed };
      Assert.Same(renamed, list.SelectedItem); Assert.Equal("Kilo", list.DisplayValue); Assert.Equal(0, list.SelectedIndex);
      list.ItemsSource = null;
      Assert.Equal("KG", list.SelectedValue); Assert.Equal(-1, list.SelectedIndex);
   }

   [Fact]
   public void ChangesOfTheSourceAreFollowed() {
      var source = new ObservableCollection<string> { "B" };
      var list = new MatrixDropDownList { ItemsSource = source, SelectedItem = "B" };
      source.Add("C"); source.Insert(0, "A");
      Assert.Equal(["A", "B", "C"], Show(list)); Assert.Equal(1, list.SelectedIndex);
      source.Remove("C"); source.Move(0, 1);
      Assert.Equal(["B", "A"], Show(list)); Assert.Equal(0, list.SelectedIndex);
      list.ItemsSource = null; source.Add("D");
      Assert.Empty(list.Rows);
   }

   [Fact]
   public void ChangesFromAnotherThreadGoThroughDispatch() {
      var queue = new List<Action>();
      var source = new ObservableCollection<string> { "A" };
      var list = new MatrixDropDownList { ItemsSource = source, Dispatch = action => { queue.Add(action); return true; } };
      source.Add("B");
      Assert.Single(list.Rows);
      Assert.Single(queue)();
      Assert.Equal(["A", "B"], Show(list));
   }

   [Fact]
   public void MultipleSelectionChecksAndUnchecksInSourceOrder() {
      var list = Units(); list.AllowMultiple = true;
      Assert.All(list.Rows.Where(row => row.IsItem), row => Assert.True(row.ShowCheckBox));
      Assert.False(list.Choose(Row(list, "Kilogram"))); list.Choose(Row(list, "Meter"));
      Assert.Equal("Meter, Kilogram", list.DisplayValue); Assert.Same(Meter, list.SelectedItem); Assert.Equal(0, list.SelectedIndex);
      Assert.Equal([Kilogram, Meter], list.SelectedItems!.Cast<Unit>()); Assert.Equal(["KG", "M"], list.SelectedValues!.Cast<string>());
      list.CollapseAll(); list.SearchText = "piece";
      Assert.Equal("Meter, Kilogram", list.DisplayValue);
      list.SearchText = ""; list.ExpandAll(); list.Choose(Row(list, "Meter"));
      Assert.Equal("Kilogram", list.DisplayValue); Assert.Equal("Not checked", Row(list, "Meter").StateText); Assert.Equal("Checked", Row(list, "Kilogram").StateText);
      list.SelectedItem = Gram;
      Assert.Equal([Gram], list.SelectedItems!.Cast<Unit>());
   }

   [Fact]
   public void BoundListsAreUpdatedInPlaceAndFollowed() {
      var items = new ObservableCollection<Unit> { Gram };
      var values = new List<string>();
      var list = Units(); list.AllowMultiple = true; list.SelectedItems = items; list.SelectedValues = values;
      // The list set last decides: an empty one clears the selection.
      Assert.Empty(items);
      items.Add(Gram);
      Assert.Equal("Gram", list.DisplayValue); Assert.Equal(["G"], values);
      list.Choose(Row(list, "Meter"));
      Assert.Equal([Gram, Meter], items); Assert.Equal(["G", "M"], values);
      items.Clear();
      Assert.False(list.HasSelection); Assert.Empty(values);
      Assert.Same(items, list.SelectedItems); Assert.Same(values, list.SelectedValues);
   }

   [Fact]
   public void ReadOnlyListIsReplacedOnTheNextChoice() {
      var list = Units(); list.AllowMultiple = true;
      var start = new[] { Gram };
      list.SelectedItems = start;
      Assert.Same(start, list.SelectedItems);
      list.Choose(Row(list, "Meter"));
      Assert.Equal([Gram, Meter], list.SelectedItems!.Cast<Unit>()); Assert.Single(start);
   }

   [Fact]
   public void OrderOfSettingsDoesNotLoseABoundSelection() {
      // Markup may set the lists before the choices and before AllowMultiple.
      var items = new ObservableCollection<Unit> { Kilogram, Meter };
      var list = new MatrixDropDownList { SelectedItems = items, ItemsSource = new[] { Meter, Gram, Kilogram }, DisplayMemberPath = "Name" };
      Assert.Equal([Kilogram, Meter], items); Assert.Equal("Meter", list.DisplayValue);
      list.AllowMultiple = true;
      Assert.Equal([Kilogram, Meter], items); Assert.Equal("Meter, Kilogram", list.DisplayValue);
   }

   [Fact]
   public void SelectionChangedIsRaisedOncePerChangeWithTheDifference() {
      var list = Units(); list.AllowMultiple = true;
      var events = new List<MatrixDropDownSelectionChangedEventArgs>();
      list.SelectionChanged += (_, e) => events.Add(e);
      list.Choose(Row(list, "Gram")); list.Choose(Row(list, "Meter"));
      Assert.Equal(2, events.Count); Assert.Equal([Meter], events[1].AddedItems.Cast<Unit>()); Assert.Empty(events[1].RemovedItems);
      Assert.Equal("G", events[1].OldValue); Assert.Equal("M", events[1].NewValue);
      list.SelectedItem = Meter;
      Assert.Equal(3, events.Count); Assert.Equal([Gram], events[2].RemovedItems.Cast<Unit>());
      list.SelectedItem = Meter; list.SearchText = "x"; list.CollapseAll();
      Assert.Equal(3, events.Count);
   }

   [Fact]
   public void TypeNamesNeverBecomeText() {
      var list = new MatrixDropDownList { ItemsSource = new object?[] { new Owner(), 5, null, DayOfWeek.Monday } };
      Assert.Equal(["", "5", "Monday"], Show(list));
      list.SelectedIndex = 3;
      Assert.Equal(DayOfWeek.Monday, list.SelectedItem); Assert.Equal(3, list.SelectedIndex);
   }

   [Fact]
   public void TogglingAGroupOnlyMovesItsOwnRows() {
      var list = new MatrixDropDownList { GroupMemberPath = "Group", DisplayMemberPath = "Name", ItemsSource = Enumerable.Range(0, 500).Select(i => new Unit($"{i}", $"Item {i}", i < 490 ? "Big" : "Small")).ToArray() };
      var first = list.Rows[0]; var actions = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
      ((System.Collections.Specialized.INotifyCollectionChanged)list.Rows).CollectionChanged += (_, e) => actions.Add(e.Action);
      list.SetExpanded(Row(list, "Small"), false);
      Assert.Equal(10, actions.Count); Assert.All(actions, action => Assert.Equal(System.Collections.Specialized.NotifyCollectionChangedAction.Remove, action));
      actions.Clear(); list.SetExpanded(Row(list, "Big"), false);
      Assert.Equal([System.Collections.Specialized.NotifyCollectionChangedAction.Reset], actions); Assert.Same(first, list.Rows[0]);
   }

   [Fact]
   public void SourceDoesNotKeepTheListAlive() {
      var source = new ObservableCollection<string> { "A" };
      var reference = Attach(source);
      GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
      Assert.False(reference.TryGetTarget(out _));
      source.Add("B");

      [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
      static WeakReference<MatrixDropDownList> Attach(ObservableCollection<string> source) => new(new MatrixDropDownList { ItemsSource = source });
   }
}
