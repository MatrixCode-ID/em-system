using Em.Api.Core.Models;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Navigations;

namespace Em.Ui.Wpf.Core.Tests;

public sealed class ApprovalEditorTests {
   [Theory]
   [InlineData(true)]
   [InlineData(false)]
   public void ConfirmationEnforcesReasonWithoutChangingInput(bool required) {
      var vm = new ApprovalDecisionDialogVm("Decide", "Context", required);
      var confirmed = 0;
      vm.Confirmed += () => confirmed++;
      vm.Note = "  ";
      Assert.Equal(!required, vm.ConfirmCommandAllowed());
      vm.ConfirmCommand();
      Assert.Equal(required ? 0 : 1, confirmed);
      vm.Note = "  Reviewed  ";
      Assert.True(vm.Commands[nameof(vm.ConfirmCommand)]!.CanExecute());
      vm.ConfirmCommand();
      Assert.Equal(required ? 1 : 2, confirmed);
      Assert.Equal("  Reviewed  ", vm.Note);
   }

   [Theory]
   [InlineData("Void")]
   [InlineData("Void all")]
   [InlineData("Reinstate")]
   public void VoidConfirmationRequiresFifteenTrimmedCharacters(string action) {
      var vm = new ApprovalDecisionDialogVm(action, "Context", true);
      vm.Note = "  short reason  "; Assert.False(vm.ConfirmCommandAllowed());
      vm.Note = "  123456789012345  "; Assert.True(vm.ConfirmCommandAllowed());
      Assert.Equal("  123456789012345  ", vm.Note);
   }
   [Fact]
   public void SignerDraftPromotesUsersAndDynamicWithoutDuplicateBackups() {
      var vm = new ApprovalSignerSettingsVm();
      var step = new ApprovalSignerStepVm(vm, new ApprovalSystemStep(1, "Review"));
      var first = new ApprovalPoolItem("first", "First User", true);
      var second = new ApprovalPoolItem("second", "Second User", true);
      vm.DropSignerCommand(new(step, first));
      vm.DropSignerCommand(new(step, second));
      vm.DropSignerCommand(new(step, second));
      Assert.Equal(first, step.Primary!.User);
      Assert.Single(step.Backups);
      vm.MakeSignerCommand(step.Backups[0]);
      Assert.Equal(second, step.Primary!.User);
      Assert.Equal(first, Assert.Single(step.Backups).User);
      vm.DropSignerCommand(new(step, vm.DynamicSigner));
      Assert.True(step.Primary!.User.Dynamic);
      Assert.Equal(2, step.Backups.Count);
      vm.MakeSignerCommand(step.Backups[0]);
      Assert.DoesNotContain(step.Backups, x => x.User.Dynamic);
      Assert.Equal(2, step.Candidates.Count);
      vm.RemoveCommand(step.Primary!);
      Assert.Null(step.Primary);
      Assert.Single(step.Candidates);
   }

   [Fact]
   public void InactivePoolUserCannotBeAssigned() {
      var vm = new ApprovalSignerSettingsVm();
      var step = new ApprovalSignerStepVm(vm, new ApprovalSystemStep(1, "Review"));
      var inactive = new ApprovalPoolItem("old", "Old User", false);
      Assert.False(vm.DropSignerCommandAllowed(new(step, inactive)));
      vm.DropSignerCommand(new(step, inactive));
      Assert.Null(step.Primary);
      Assert.Empty(step.Backups);
      Assert.Equal("DS", vm.DynamicSigner.Initials);
      Assert.Equal("OU", inactive.Initials);
   }

   [Fact]
   public void SkipIsAlternateOnlyClearsBackupsAndCountsNotSetSteps() {
      var vm = new ApprovalSignerSettingsVm();
      var main = new ApprovalSignerSetVm(vm, null);
      var urgent = new ApprovalSignerSetVm(vm, new ApprovalAlternateSet("Urgent", "Urgent", "Shorter route"));
      var mainStep = new ApprovalSignerStepVm(vm, main, new ApprovalSystemStep(1, "Review"));
      var altStep = new ApprovalSignerStepVm(vm, urgent, new ApprovalSystemStep(1, "Review"));
      var altOther = new ApprovalSignerStepVm(vm, urgent, new ApprovalSystemStep(2, "Approve"));
      main.Steps.Add(mainStep); urgent.Steps.Add(altStep); urgent.Steps.Add(altOther);
      vm.Sets.Add(main); vm.Sets.Add(urgent);
      Assert.Equal("Main", main.Title); Assert.Equal("Default", main.KindText); Assert.Equal("Alternate set", urgent.KindText);
      Assert.Equal("Unassigned", mainStep.KindText); Assert.Equal("Not set", altStep.KindText);
      Assert.True(altStep.IsNotSet); Assert.False(mainStep.IsNotSet);
      Assert.Equal(2, urgent.NotSetCount); Assert.Equal("2 steps not set", urgent.NotSetText); Assert.False(main.HasNotSet);

      Assert.False(vm.DropSignerCommandAllowed(new(mainStep, vm.SkipSigner)));
      vm.SelectedStep = mainStep;
      Assert.False(vm.SkipEnabled); Assert.Same(mainStep, main.SelectedStep); Assert.Null(urgent.SelectedStep);
      Assert.False(vm.AddToSelectedStepCommandAllowed(vm.SkipSigner));
      vm.SelectedStep = altStep;
      Assert.True(vm.SkipEnabled); Assert.Null(main.SelectedStep); Assert.Same(altStep, urgent.SelectedStep);

      var user = new ApprovalPoolItem("first", "First User", true);
      var backup = new ApprovalPoolItem("second", "Second User", true);
      vm.DropSignerCommand(new(altStep, user)); vm.DropSignerCommand(new(altStep, backup));
      Assert.Single(altStep.Backups);
      vm.DropSignerCommand(new(altStep, vm.SkipSigner));
      Assert.True(altStep.IsSkip); Assert.Equal("Skip", altStep.KindText); Assert.Empty(altStep.Backups);
      Assert.False(vm.MakeSignerCommandAllowed(altStep.Primary!)); Assert.False(altStep.Primary!.CanPromote);
      Assert.Equal("Step is passed over", altStep.Primary.Caption);
      Assert.Equal(1, urgent.NotSetCount); Assert.Equal("1 step not set", urgent.NotSetText);
      vm.DropSignerCommand(new(altStep, user));
      Assert.Equal(user, altStep.Primary!.User); Assert.Empty(altStep.Backups);
      Assert.True(urgent.IsExpanded); urgent.ToggleExpandedCommand(); Assert.False(urgent.IsExpanded);
   }

   [Fact]
   public void DefinitionCaptionCountsAlternateSets() {
      var converter = new ApprovalDefinitionCaptionConverter();
      ApprovalSystemStep[] steps = [new(1, "A"), new(2, "B")];
      Assert.Equal("2 steps", converter.Convert(new ApprovalCapability(ApprovalKind.System, "X", "X", true, false, 0, [], steps), typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
      Assert.Equal("2 steps · 1 alternate set", converter.Convert(new ApprovalCapability(ApprovalKind.System, "X", "X", true, false, 0, [], steps, true,
         [new("Urgent", "Urgent", "d")]), typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
   }
}
