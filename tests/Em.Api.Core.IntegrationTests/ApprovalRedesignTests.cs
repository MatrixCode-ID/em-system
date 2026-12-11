using Em.Api.Core.Approval;
using Em.Api.Core.Models;
using Em.Api.Core.ObjectStorage;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Em.Api.Core.IntegrationTests;

public sealed class ApprovalRedesignTests(SqlServerDatabase database) {
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   [Fact]
   public async Task DataBatch_ReloadsPreviouslyTrackedEntitiesBeforeCheckingConflicts() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      string key, request;
      using (var call = fx.Call(fx.Decider, decide: true)) {
         await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "original" }), ct: Ct);
         key = (await call.Module.Roots.SingleAsync(Ct)).RootId;
      }
      using (var call = fx.Call(fx.Requester)) request = (await call.Engine.SubmitDataAsync(
         DataChange.Update(new Root { RootId = key, Text = "original" }, new Root { RootId = key, Text = "proposal" }), ct: Ct)).ApprovalRequestId;
      using var decider = fx.Call(fx.Decider, decide: true);
      await decider.Module.Roots.SingleAsync(Ct);
      using (var concurrent = fx.Call(fx.Decider, decide: true))
         await concurrent.Module.Roots.Where(x => x.RootId == key).ExecuteUpdateAsync(s => s.SetProperty(x => x.Text, "concurrent"), Ct);
      Assert.False(Assert.Single((await decider.Engine.DataDecideAllAsync(new("Test Data", [request], ApprovalDataBatchAction.Approve, null), Ct)).Items).Success);
      Assert.Equal("concurrent", (await decider.Module.Roots.SingleAsync(Ct)).Text);
   }

   [Fact]
   public async Task DataBatch_IndependentDecisionsConflictsMissingRowsPermissionsAndHistory() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      string created, conflict, missing, good, withdrawn, rejected;
      string conflictKey, missingKey;
      using (var call = fx.Call(fx.Decider, decide: true)) {
         created = (await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "original" }), ct: Ct)).ApprovalRequestId;
         conflictKey = (await call.Module.Roots.SingleAsync(Ct)).RootId;
         await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "missing" }), ct: Ct);
         missingKey = (await call.Module.Roots.SingleAsync(x => x.Text == "missing", Ct)).RootId;
         Assert.Contains(await call.Engine.BySubjectAsync(ApprovalKind.Data, "Test Data", ApprovalSubjectKey.Serialize(new[] { conflictKey }), Ct), x => x.cApprovalRequestId == created);
      }
      using (var call = fx.Call(fx.Requester)) {
         conflict = (await call.Engine.SubmitDataAsync(DataChange.Update(new Root { RootId = conflictKey, Text = "original" }, new Root { RootId = conflictKey, Text = "proposal" }), ct: Ct)).ApprovalRequestId;
         missing = (await call.Engine.SubmitDataAsync(DataChange.Update(new Root { RootId = missingKey, Text = "missing" }, new Root { RootId = missingKey, Text = "proposal" }), ct: Ct)).ApprovalRequestId;
         good = (await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "good" }), ct: Ct)).ApprovalRequestId;
         withdrawn = (await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "withdraw" }), ct: Ct)).ApprovalRequestId;
         rejected = (await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "reject" }), ct: Ct)).ApprovalRequestId;
         await call.Module.Roots.Where(x => x.RootId == conflictKey).ExecuteUpdateAsync(s => s.SetProperty(x => x.Text, "concurrent"), Ct);
         await call.Module.Roots.Where(x => x.RootId == missingKey).ExecuteDeleteAsync(Ct);
         Assert.False(Assert.Single((await call.Engine.DataDecideAllAsync(new("Test Data", [good], ApprovalDataBatchAction.Approve, null), Ct)).Items).Success);
         Assert.True(Assert.Single((await call.Engine.DataDecideAllAsync(new("Test Data", [withdrawn], ApprovalDataBatchAction.Withdraw, "Changed mind"), Ct)).Items).Success);
      }
      using (var call = fx.Call(fx.Decider, decide: true)) {
         var result = await call.Engine.DataDecideAllAsync(new("Test Data", [conflict, missing, good], ApprovalDataBatchAction.Approve, null), Ct);
         Assert.False(result.Items[0].Success); Assert.Contains("conflict", result.Items[0].Message!);
         Assert.False(result.Items[1].Success); Assert.Contains("no longer exists", result.Items[1].Message!);
         Assert.True(result.Items[2].Success);
         Assert.Equal("concurrent", (await call.Core.ta_ApprovalRequestItemFields.SingleAsync(x => x.cApprovalRequestItemFieldConflict, Ct)).cApprovalRequestItemFieldCurrent);
         var key = (await call.Engine.DetailAsync(good, Ct)).Header.cSubjectKey;
         Assert.NotNull(key);
         Assert.Contains(await call.Engine.BySubjectAsync(ApprovalKind.Data, "Test Data", key!, Ct), x => x.cApprovalRequestId == good);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DataDecideAllAsync(new("Test Data", [rejected], ApprovalDataBatchAction.Reject, " "), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DataDecideAllAsync(new("Test Data", [rejected], ApprovalDataBatchAction.Withdraw, null), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DataDecideAllAsync(new("Test Data", Enumerable.Repeat(rejected, 201).ToArray(), ApprovalDataBatchAction.Approve, null), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DataDecideAllAsync(new("Test Data", [], ApprovalDataBatchAction.Approve, null), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DataDecideAllAsync(new("Test Data", null!, ApprovalDataBatchAction.Approve, null), Ct))).StatusCode);
         Assert.False(Assert.Single((await call.Engine.DataDecideAllAsync(new("Other", [rejected], ApprovalDataBatchAction.Approve, null), Ct)).Items).Success);
         Assert.False(Assert.Single((await call.Engine.DataDecideAllAsync(new("Test Data", [withdrawn], ApprovalDataBatchAction.Approve, null), Ct)).Items).Success);
         fx.SetDataBatchPolicy(false);
         Assert.False((await call.Engine.CapabilitiesAsync(Ct)).Single(x => x.Kind == ApprovalKind.Data).AllowBatchSign);
         Assert.False(Assert.Single((await call.Engine.DataDecideAllAsync(new("Test Data", [rejected], ApprovalDataBatchAction.Approve, null), Ct)).Items).Success);
         fx.SetDataBatchPolicy(true);
         Assert.True(Assert.Single((await call.Engine.DataDecideAllAsync(new("Test Data", [rejected], ApprovalDataBatchAction.Reject, "Not needed"), Ct)).Items).Success);
      }
      foreach (var id in new[] { Defaults.AdminUserId, Defaults.DebuggerUserId }) {
         using var call = fx.Call(id, admin: true, debug: id == Defaults.DebuggerUserId);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DataDecideAllAsync(new("Test Data", [good], ApprovalDataBatchAction.Approve, null), Ct))).StatusCode);
      }
   }

   [Fact]
   public async Task DataTree_DeferredKeysConflictOverrideDeleteRestoreAndHistory() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      string request;
      using (var call = fx.Call(fx.Requester)) {
         var result = await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "first" })
            .With(DataChange.Create(new Child { Text = "child" })), "Create tree", Ct);
         request = result.ApprovalRequestId;
         Assert.False(result.AppliedImmediately);
         Assert.Empty(await call.Module.Roots.ToArrayAsync(Ct));
         Assert.Equal(2, await call.Core.ta_ApprovalRequestItems.CountAsync(x => x.cApprovalRequestId == request && x.json_object != null, Ct));
      }
      string rootId;
      using (var call = fx.Call(fx.Decider, decide: true)) {
         Assert.True((await call.Engine.DecideAsync(new(request, true), Ct)).Applied);
         var root = await call.Module.Roots.SingleAsync(Ct); rootId = root.RootId;
         Assert.Equal(rootId, (await call.Module.Children.SingleAsync(Ct)).RootId);
         Assert.False(string.IsNullOrEmpty(rootId));
         Assert.All(await call.Core.ta_ApprovalRequestItems.Where(x => x.cApprovalRequestId == request).ToArrayAsync(Ct), x => Assert.Null(x.json_object));
      }
      string update;
      using (var call = fx.Call(fx.Requester)) {
         update = (await call.Engine.SubmitDataAsync(DataChange.Update(new Root { RootId = rootId, Text = "first" },
            new Root { RootId = rootId, Text = "proposed" }), ct: Ct)).ApprovalRequestId;
         await call.Module.Roots.Where(x => x.RootId == rootId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Text, "concurrent"), Ct);
      }
      using (var call = fx.Call(fx.Decider, decide: true)) {
         Assert.False((await call.Engine.DecideAsync(new(update, true), Ct)).Applied);
         Assert.Equal("concurrent", (await call.Module.Roots.AsNoTracking().SingleAsync(Ct)).Text);
         var field = await call.Core.ta_ApprovalRequestItemFields.SingleAsync(Ct);
         Assert.True(field.cApprovalRequestItemFieldConflict);
         Assert.True((await call.Engine.DecideAsync(new(update, true, Overrides: [new(field.cApprovalRequestItemId, nameof(Root.Text), "Reviewed the concurrent change")]), Ct)).Applied);
         Assert.Equal("proposed", (await call.Module.Roots.AsNoTracking().SingleAsync(Ct)).Text);
      }
      using (var call = fx.Call(fx.Decider, decide: true)) {
         var deletion = await call.Engine.SubmitDataAsync(DataChange.Delete(new Root { RootId = rootId }), ct: Ct);
         Assert.True(deletion.AppliedImmediately);
         var row = await call.Module.Roots.AsNoTracking().SingleAsync(Ct);
         Assert.True(row.Deleted); Assert.NotNull(row.DeletedAt);
         await call.Engine.SubmitDataAsync(DataChange.Restore(new Root { RootId = rootId }), ct: Ct);
         row = await call.Module.Roots.AsNoTracking().SingleAsync(Ct);
         Assert.False(row.Deleted); Assert.Null(row.DeletedAt);
         var child = await call.Module.Children.AsNoTracking().SingleAsync(Ct);
         await call.Engine.SubmitDataAsync(DataChange.Update(row, row).With(DataChange.Delete(child)), ct: Ct);
         Assert.Empty(await call.Module.Children.ToArrayAsync(Ct));
      }
      string rejected;
      using (var call = fx.Call(fx.Requester)) rejected = (await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "reject" }), ct: Ct)).ApprovalRequestId;
      using (var call = fx.Call(fx.Decider, decide: true)) {
         await call.Engine.DecideAsync(new(rejected, false, Note: "No longer needed"), Ct);
         Assert.NotNull((await call.Core.ta_ApprovalRequestItems.SingleAsync(x => x.cApprovalRequestId == rejected, Ct)).json_object);
      }
      using (var call = fx.Call(fx.Requester)) {
         var withdrawn = await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "withdraw" }), ct: Ct);
         await call.Engine.WithdrawAsync(withdrawn.ApprovalRequestId, "Replaced draft", Ct);
         Assert.Equal(ApprovalStage.Cancelled, (await call.Core.ta_ApprovalRequests.FindAsync([withdrawn.ApprovalRequestId], Ct))!.cApprovalRequestStage);
      }
      using (var call = fx.Call(Defaults.AdminUserId, admin: true)) {
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SubmitDataAsync(DataChange.Create(new Root()), ct: Ct))).StatusCode);
      }
   }

   [Fact]
   public async Task System_ParallelLevelsBackupAdminVoidReinstateAndUnresolvedDynamicSigner() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      using (var call = fx.Call(fx.Admin, admin: true)) {
         await call.Engine.SaveSignerSettingsAsync("Test System", [new("Prepared", true, null, []),
            new("Check A", false, fx.Decider, [fx.Backup]), new("Check B", false, fx.Decider, []), new("Finish", false, fx.Decider, [])], Ct);
      }
      string request;
      using (var call = fx.Call(fx.Requester)) {
         request = await call.Engine.RequestAsync("Test System", "subject", "Subject summary", "Second line", Ct);
         var header = await call.Core.ta_ApprovalRequests.FindAsync([request], Ct);
         Assert.Equal(2, header!.cApprovalRequestLevel);
         Assert.Equal("Second line", header.cSubSummary);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RequestAsync("Test System", "short", "Too short", Ct))).StatusCode);
         Assert.Single(await call.Core.ta_ApprovalRequestSignatures.Where(x => x.cApprovalRequestId == request).ToArrayAsync(Ct));
         Assert.Equal(409, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RequestAsync("Test System", "subject", "Duplicate request", Ct))).StatusCode);
      }
      string Step(Call call, string name) => call.Core.ta_ApprovalRequestSteps.Single(x => x.cApprovalRequestId == request && x.cApprovalRequestStepName == name).cApprovalRequestStepId;
      using (var call = fx.Call(fx.Requester)) {
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DecideAsync(new(request, true, Step(call, "Check A")), Ct))).StatusCode);
      }
      using (var call = fx.Call(fx.Backup)) {
         Assert.True((await call.Engine.DecideAsync(new(request, true, Step(call, "Check A")), Ct)).Applied);
         Assert.Equal(2, (await call.Core.ta_ApprovalRequests.FindAsync([request], Ct))!.cApprovalRequestLevel);
         Assert.True((await call.Core.ta_ApprovalRequestSignatures.SingleAsync(x => x.cUserId == fx.Backup, Ct)).cApprovalRequestSignatureBackup);
      }
      using (var call = fx.Call(fx.Decider)) {
         await call.Engine.DecideAsync(new(request, true, Step(call, "Check B")), Ct);
         Assert.Equal(3, (await call.Core.ta_ApprovalRequests.FindAsync([request], Ct))!.cApprovalRequestLevel);
      }
      using (var call = fx.Call(fx.Admin, admin: true)) {
         await call.Engine.DecideAsync(new(request, true, Step(call, "Finish")), Ct);
         Assert.True((await call.Core.ta_ApprovalRequestSignatures.SingleAsync(x => x.cUserId == fx.Admin, Ct)).cApprovalRequestSignatureAdmin);
         Assert.Equal(ApprovalStage.Approved, (await call.Engine.FindByKeyAsync("Test System", "subject", Ct))!.cApprovalRequestStage);
         var replacement = await call.Engine.ReinstateAsync(request, "Replacement", "Recheck the complete request", Ct);
         Assert.NotEqual(request, replacement);
         Assert.Equal(ApprovalStage.ReinstatedAfterFinish, (await call.Core.ta_ApprovalRequests.FindAsync([request], Ct))!.cApprovalRequestStage);
         var reinstated = (await call.Core.ta_ApprovalRequests.FindAsync([replacement], Ct))!;
         Assert.Equal(request, reinstated.cReinstateOf);
         Assert.Equal("Second line", reinstated.cSubSummary);
         await call.Engine.VoidAsync(replacement, "Edit subject before resubmission", Ct);
         Assert.Equal(ApprovalStage.Cancelled, (await call.Core.ta_ApprovalRequests.FindAsync([replacement], Ct))!.cApprovalRequestStage);
         var another = await call.Engine.RequestAsync("Test System", "subject", "Retry request", Ct);
         Assert.NotEqual(replacement, another);
         var step = await call.Core.ta_ApprovalRequestSteps.FirstAsync(x => x.cApprovalRequestId == another && x.cApprovalRequestStepName == "Check A", Ct);
         await call.Engine.DecideAsync(new(another, false, step.cApprovalRequestStepId, "Rejected"), Ct);
         Assert.Equal(ApprovalStage.Rejected, (await call.Engine.FindByKeyAsync("Test System", "subject", Ct))!.cApprovalRequestStage);
         Assert.Equal(409, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RequestAsync("Test System", "missing", "Unresolved DS", Ct))).StatusCode);
         await call.Engine.RequestAsync("Test System", "after-failure", "Retry in the same scope", Ct);
         Assert.False(await call.Core.ta_ApprovalRequests.AnyAsync(x => x.cSubjectKey == "missing", Ct));
      }
   }

   [Fact]
   public async Task System_AlternateSetIsOptInSkipsStepsRejectsUnsetStepsAndSurvivesReinstate() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      ApprovalSignerSetting[] main = [new("Prepared", true, null, []), new("Check A", false, fx.Decider, [fx.Backup]), new("Check B", false, fx.Decider, []), new("Finish", false, fx.Decider, [])];
      using (var call = fx.Call(fx.Admin, admin: true)) await call.Engine.SaveSignerSettingsAsync("Test System", main, Ct);
      using (var call = fx.Call(fx.Requester)) {
         // A set with no signer rows is rejected; the main set keeps working; an undeclared set is a bad request.
         var unset = await Assert.ThrowsAsync<ActionException>(() => call.Engine.RequestAsync("Test System", "early", "Urgent too early", null, "Urgent", Ct));
         Assert.Equal(409, unset.StatusCode);
         Assert.Contains("Urgent route", unset.Message); Assert.Contains("Prepared", unset.Message);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RequestAsync("Test System", "nope", "Unknown set name", null, "Nope", Ct))).StatusCode);
         var plain = await call.Engine.RequestAsync("Test System", "plain", "Main set request", null, null, Ct);
         Assert.Null((await call.Core.ta_ApprovalRequests.FindAsync([plain], Ct))!.cApprovalRequestSet);
         Assert.DoesNotContain(await call.Core.ta_ApprovalRequestSteps.Where(x => x.cApprovalRequestId == plain).ToArrayAsync(Ct), x => x.cApprovalRequestStepStage == ApprovalStepStatus.Skipped);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SaveSignerSettingsAsync("Test System", main, [], Ct))).StatusCode);
      }
      using (var call = fx.Call(fx.Admin, admin: true)) {
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SaveSignerSettingsAsync("Test System", main,
            [new("Urgent", "Check A", false, true, fx.Decider, [])], Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SaveSignerSettingsAsync("Test System", main,
            [new("Other", "Check A", false, true, null, [])], Ct))).StatusCode);
         // Finish is left out first: the set is incomplete.
         await call.Engine.SaveSignerSettingsAsync("Test System", main,
            [new("urgent", "Prepared", true, false, null, []), new("Urgent", "Check A", false, true, null, []), new("Urgent", "Check B", false, true, null, [])], Ct);
      }
      using (var call = fx.Call(fx.Requester)) {
         var missing = await Assert.ThrowsAsync<ActionException>(() => call.Engine.RequestAsync("Test System", "early", "Urgent missing finish", null, "Urgent", Ct));
         Assert.Equal(409, missing.StatusCode); Assert.Contains("Finish", missing.Message);
      }
      using (var call = fx.Call(fx.Admin, admin: true)) {
         await call.Engine.SaveSignerSettingsAsync("Test System", main,
            [new("Urgent", "Prepared", true, false, null, []), new("Urgent", "Check A", false, true, null, []), new("Urgent", "Check B", false, true, null, []),
             new("Urgent", "Finish", false, false, fx.Backup, [fx.Decider])], Ct);
         // A main-only save (the original action) keeps the alternate rows.
         await call.Engine.SaveSignerSettingsAsync("Test System", main, Ct);
         var settings = await call.Engine.SignerSettingsAsync("Test System", Ct);
         Assert.Equal("Urgent", Assert.Single(settings.AlternateSets!).Name);
         Assert.Equal(4, settings.Alternates!.Length);
         Assert.Equal([fx.Decider], settings.Alternates.Single(x => x.StepName == "Finish").Backups);
      }
      string request;
      using (var call = fx.Call(fx.Requester)) {
         request = await call.Engine.RequestAsync("Test System", "urgent", "Urgent set request", null, "urgent", Ct);
         var header = (await call.Core.ta_ApprovalRequests.FindAsync([request], Ct))!;
         Assert.Equal("Urgent", header.cApprovalRequestSet);
         Assert.Equal(3, header.cApprovalRequestLevel);
         var steps = await call.Core.ta_ApprovalRequestSteps.Where(x => x.cApprovalRequestId == request).ToArrayAsync(Ct);
         var skipped = steps.Where(x => x.cApprovalRequestStepStage == ApprovalStepStatus.Skipped).ToArray();
         Assert.Equal(["Check A", "Check B"], skipped.Select(x => x.cApprovalRequestStepName).Order().ToArray());
         Assert.All(skipped, x => Assert.Equal(ApprovalStepKind.Skip, x.cApprovalRequestStepKind));
         var skippedIds = skipped.Select(x => x.cApprovalRequestStepId).ToArray();
         Assert.False(await call.Core.ta_ApprovalRequestStepCandidates.AnyAsync(x => skippedIds.Contains(x.cApprovalRequestStepId), Ct));
         var detail = await call.Engine.DetailAsync(request, Ct);
         Assert.Equal("Urgent route", detail.Set!.Title);
         Assert.Null((await call.Engine.DetailAsync(await call.Core.ta_ApprovalRequests.Where(x => x.cSubjectKey == "plain").Select(x => x.cApprovalRequestId).SingleAsync(Ct), Ct)).Set);
      }
      using (var call = fx.Call(fx.Decider)) {
         // The main-set signer of a skipped step is not involved; Decider is only a backup of Finish here.
         var waiting = await call.Engine.ListAsync(new ApprovalQuery(ApprovalKind.System, "Test System", WaitingForMeOnly: true), Ct);
         Assert.Contains(waiting.Items, x => x.cApprovalRequestId == request);
         var finish = await call.Core.ta_ApprovalRequestSteps.SingleAsync(x => x.cApprovalRequestId == request && x.cApprovalRequestStepName == "Finish", Ct);
         await call.Engine.DecideAsync(new(request, true, finish.cApprovalRequestStepId), Ct);
         Assert.Equal(ApprovalStage.Approved, (await call.Core.ta_ApprovalRequests.FindAsync([request], Ct))!.cApprovalRequestStage);
      }
      using (var call = fx.Call(fx.Admin, admin: true)) {
         var replacement = await call.Engine.ReinstateAsync(request, "Urgent replacement", "Recheck the urgent request", Ct);
         Assert.Equal("Urgent", (await call.Core.ta_ApprovalRequests.FindAsync([replacement], Ct))!.cApprovalRequestSet);
         Assert.Equal(2, await call.Core.ta_ApprovalRequestSteps.CountAsync(x => x.cApprovalRequestId == replacement && x.cApprovalRequestStepStage == ApprovalStepStatus.Skipped, Ct));
         // A set whose remaining steps sign immediately or are skipped completes on submit.
         await call.Engine.SaveSignerSettingsAsync("Test System", main,
            [new("Urgent", "Prepared", true, false, null, []), new("Urgent", "Check A", false, true, null, []), new("Urgent", "Check B", false, true, null, []), new("Urgent", "Finish", false, true, null, [])], Ct);
      }
      using (var call = fx.Call(fx.Requester)) {
         var instant = await call.Engine.RequestAsync("Test System", "instant", "All skipped request", null, "Urgent", Ct);
         Assert.Equal(ApprovalStage.Approved, (await call.Core.ta_ApprovalRequests.FindAsync([instant], Ct))!.cApprovalRequestStage);
      }
   }

   [Fact]
   public async Task WrapperBatchCapturesLevelsFiltersDatesAndValidatesVoid() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      using (var call = fx.Call(fx.Admin, admin: true))
         await call.Engine.SaveSignerSettingsAsync("Test System", [new("Prepared", true, null, []), new("Check A", false, fx.Decider, [fx.Backup]), new("Check B", false, fx.Decider, []), new("Finish", false, fx.Decider, [])], Ct);
      string id;
      using (var call = fx.Call(fx.Requester)) id = await call.Engine.RequestAsync("Test System", "batch", "Batch subject summary", Ct);
      fx.SetBatchPolicy(false);
      using (var call = fx.Call(fx.Backup)) {
         Assert.False(Assert.Single((await call.Engine.SignAllAsync(new("Test System", null, ApprovalSignAllScope.Mine, null), Ct)).Items).Success);
         Assert.False((await call.Engine.CapabilitiesAsync(Ct)).Single(x => x.Name == "Test System").AllowBatchSign);
         Assert.False(Assert.Single((await call.Engine.VoidAllAsync(new([id], "A sufficiently detailed void reason"), Ct)).Items).Success);
      }
      fx.SetBatchPolicy(true);
      using (var call = fx.Call(Defaults.DebuggerUserId, debug: true))
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SignAllAsync(new("Test System", null, ApprovalSignAllScope.Mine, null), Ct))).StatusCode);
      using (var call = fx.Call(fx.Backup)) {
         var result = await call.Engine.SignAllAsync(new("Test System", null, ApprovalSignAllScope.Mine, null), Ct);
         Assert.True(Assert.Single(result.Items).Success);
         Assert.Equal(2, (await call.Engine.DetailAsync(id, Ct)).Header.cApprovalRequestLevel);
      }
      using (var call = fx.Call(fx.Requester)) {
         Assert.False(Assert.Single((await call.Engine.SignAllAsync(new("Test System", [id], ApprovalSignAllScope.Mine, null), Ct)).Items).Success);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SignAllAsync(new(null, [id], ApprovalSignAllScope.AllActiveSteps, null), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.VoidAllAsync(new([id], "short"), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.VoidAsync(id, "short", Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.ReinstateAsync(id, "Batch subject summary", "short", Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SignAllAsync(new(null, Enumerable.Repeat(id, 201).ToArray(), ApprovalSignAllScope.Mine, null), Ct))).StatusCode);
         Assert.Equal(0, (await call.Engine.ListAsync(new(DateFrom: DateTime.Today.AddDays(1)), Ct)).Total);
         Assert.Contains(await call.Engine.YearMonthsAsync(new(ApprovalKind.System, "Test System"), Ct), x => x.Year == DateTime.Today.Year && x.Month == DateTime.Today.Month);
      }
      using (var call = fx.Call(fx.Admin, admin: true)) {
         Assert.True(Assert.Single((await call.Engine.SignAllAsync(new(null, [id], ApprovalSignAllScope.AllActiveSteps, "Reviewed"), Ct)).Items).Success);
         Assert.Equal(3, (await call.Engine.DetailAsync(id, Ct)).Header.cApprovalRequestLevel);
      }
      using (var call = fx.Call(fx.Decider)) {
         Assert.True(Assert.Single((await call.Engine.SignAllAsync(new("Test System", null, ApprovalSignAllScope.Mine, null), Ct)).Items).Success);
         Assert.Equal(ApprovalStage.Approved, (await call.Engine.DetailAsync(id, Ct)).Header.cApprovalRequestStage);
      }
      using (var call = fx.Call(fx.Requester)) {
         var result = await call.Engine.VoidAllAsync(new([id, "missing"], "A sufficiently detailed void reason"), Ct);
         Assert.True(result.Items[0].Success); Assert.False(result.Items[1].Success);
      }
   }
   [Fact]
   public async Task MissingEntityAndIncompatibleCreateSnapshotCanStillBeRejected() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      string rootId;
      using (var call = fx.Call(fx.Decider, decide: true)) {
         await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "original" }), ct: Ct);
         rootId = (await call.Module.Roots.SingleAsync(Ct)).RootId;
      }
      string missing;
      string incompatible;
      using (var call = fx.Call(fx.Requester)) {
         missing = (await call.Engine.SubmitDataAsync(DataChange.Update(new Root { RootId = rootId, Text = "original" }, new Root { RootId = rootId, Text = "changed" }), ct: Ct)).ApprovalRequestId;
         incompatible = (await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "stale schema" }), ct: Ct)).ApprovalRequestId;
         await call.Module.Roots.ExecuteDeleteAsync(Ct);
         await call.Core.ta_ApprovalRequestItems.Where(x => x.cApprovalRequestId == incompatible)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.json_object, "{\"unexpected\":true}"), Ct);
      }
      foreach (var request in new[] { missing, incompatible }) {
         using (var call = fx.Call(fx.Decider, decide: true))
            Assert.Equal(409, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DecideAsync(new(request, true), Ct))).StatusCode);
         using (var call = fx.Call(fx.Decider, decide: true)) {
            await call.Engine.DecideAsync(new(request, false, Note: "Source changed"), Ct);
            Assert.Equal(ApprovalStage.Rejected, (await call.Core.ta_ApprovalRequests.FindAsync([request], Ct))!.cApprovalRequestStage);
         }
      }
      using (var call = fx.Call(fx.Requester)) {
         await call.Core.ta_Users.Where(x => x.cUserId == fx.Requester).ExecuteUpdateAsync(s => s.SetProperty(x => x.cUserState, UserState.Inactive), Ct);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.SubmitDataAsync(DataChange.Create(new Root()), ct: Ct))).StatusCode);
      }
   }

   [Fact]
   public async Task Attachments_KeepExactVersionRequireAccessAndCompensateFailedMetadata() {
      await using var storage = await ObjectStoreFixture.CreateAsync(database, Ct);
      var bucket = await storage.AddBucketAsync(Ct);
      await storage.NewContext().Buckets.Where(x => x.cStoreBucketName == bucket)
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cStoreBucketName, "approval-attachments"), Ct);
      var store = storage.NewStore();
      await using var fx = await Fixture.CreateAsync(database, Ct, store);
      string request;
      using (var call = fx.Call(fx.Admin, admin: true)) {
         await call.Engine.SaveSignerSettingsAsync("Test System", new SystemDefinition().Steps
            .Select(x => new ApprovalSignerSetting(x.Name, false, fx.Decider, [])).ToArray(), Ct);
      }
      using (var call = fx.Call(fx.Requester)) request = await call.Engine.RequestAsync("Test System", "attachments", "Files request", Ct);
      string attachment;
      using (var call = fx.Call(fx.Requester)) {
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.AttachAsync(
            new(request, "unknown-comment", "document.txt"), ObjectStoreFixture.Content("invalid"), Ct))).StatusCode);
         var row = await call.Engine.AttachAsync(new(request, null, "document.txt"), ObjectStoreFixture.Content("first version"), Ct);
         attachment = row.cApprovalRequestAttachmentId;
         await store.PutAsync("approval-attachments", row.cApprovalRequestAttachmentKey, ObjectStoreFixture.Content("later version"), ct: Ct);
         Assert.Equal("first version", await ObjectStoreFixture.ReadAsync(await call.Engine.AttachmentAsync(attachment, Ct), Ct));
         await call.Core.Database.ExecuteSqlRawAsync("ALTER TABLE ta_ApprovalRequestAttachment ADD CONSTRAINT CK_TestAttachmentFailure CHECK (cApprovalRequestAttachmentName <> 'reject.txt')", Ct);
         var before = (await store.ListAsync("approval-attachments", ct: Ct)).Objects.Length;
         await Assert.ThrowsAsync<DbUpdateException>(() => call.Engine.AttachAsync(new(request, null, "reject.txt"), ObjectStoreFixture.Content("compensate"), Ct));
         Assert.Equal(before, (await store.ListAsync("approval-attachments", ct: Ct)).Objects.Length);
      }
      using (var call = fx.Call(fx.Backup)) {
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.AttachmentAsync(attachment, Ct))).StatusCode);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.AttachAsync(new(request, null, "forbidden.txt"), ObjectStoreFixture.Content("forbidden"), Ct))).StatusCode);
      }
   }

   [Fact]
   public async Task LinkedAttachments_ReadLockedSourceVersionWithoutCopyAndFailCleanlyWhenGone() {
      await using var storage = await ObjectStoreFixture.CreateAsync(database, Ct);
      var source = await storage.AddBucketAsync(Ct);
      var engineBucket = await storage.AddBucketAsync(Ct);
      await storage.NewContext().Buckets.Where(x => x.cStoreBucketName == engineBucket)
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cStoreBucketName, "approval-attachments"), Ct);
      var store = storage.NewStore();
      const string key = "records/r1/quotation.pdf";
      var first = await store.PutAsync(source, key, ObjectStoreFixture.Content("first"), ct: Ct);
      var second = await store.PutAsync(source, key, ObjectStoreFixture.Content("second version"), ct: Ct);
      await using var fx = await Fixture.CreateAsync(database, Ct, store);
      string request;
      using (var call = fx.Call(fx.Admin, admin: true)) {
         await call.Engine.SaveSignerSettingsAsync("Test System", new SystemDefinition().Steps
            .Select(x => new ApprovalSignerSetting(x.Name, false, fx.Decider, [])).ToArray(), Ct);
      }
      using (var call = fx.Call(fx.Requester)) request = await call.Engine.RequestAsync("Test System", "linked", "Linked files request", Ct);
      string firstLink, secondLink;
      using (var call = fx.Call(fx.Requester)) {
         Assert.Equal(404, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.LinkAttachmentAsync(new(request, source, Ulid.NewUlid().ToString(), 1), Ct))).StatusCode);
         Assert.Equal(404, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.LinkAttachmentAsync(new(request, "b-missing", first.Id, 1), Ct))).StatusCode);
         Assert.Equal(404, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.LinkAttachmentAsync(new(request, source, first.Id, 99), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.LinkAttachmentAsync(new(request, source, first.Id, 0), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.LinkAttachmentAsync(new(request, source, first.Id, 1, CommentId: "unknown-comment"), Ct))).StatusCode);

         var row = await call.Engine.LinkAttachmentAsync(new(request, source, first.Id, first.Version), Ct);
         firstLink = row.cApprovalRequestAttachmentId;
         Assert.Equal("quotation.pdf", row.cApprovalRequestAttachmentName);
         Assert.Equal(source, row.cApprovalRequestAttachmentBucket);
         Assert.Equal(first.Id, row.cStoreObjectId);
         Assert.Equal(first.Size, row.cApprovalRequestAttachmentSize);
         secondLink = (await call.Engine.LinkAttachmentAsync(new(request, source, second.Id, second.Version, Name: "latest.pdf"), Ct)).cApprovalRequestAttachmentId;

         // The locked version is read, never the current one, and nothing is copied to the engine bucket.
         Assert.Equal("first", await ObjectStoreFixture.ReadAsync(await call.Engine.AttachmentAsync(firstLink, Ct), Ct));
         Assert.Equal("second version", await ObjectStoreFixture.ReadAsync(await call.Engine.AttachmentAsync(secondLink, Ct), Ct));
         Assert.Empty((await store.ListAsync("approval-attachments", ct: Ct)).Objects);
         var detail = await call.Engine.DetailAsync(request, Ct);
         Assert.Equal(2, detail.Attachments.Length);

         var marker = await store.DeleteAsync(source, key, Ct);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.LinkAttachmentAsync(new(request, source, first.Id, marker.Version), Ct))).StatusCode);
      }
      using (var call = fx.Call(fx.Backup)) {
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.LinkAttachmentAsync(new(request, source, first.Id, first.Version), Ct))).StatusCode);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.AttachmentAsync(firstLink, Ct))).StatusCode);
      }
      await store.PurgeVersionAsync(source, key, first.Version, Ct);
      using (var call = fx.Call(fx.Requester)) {
         var gone = await Assert.ThrowsAsync<ActionException>(() => call.Engine.AttachmentAsync(firstLink, Ct));
         Assert.Equal(410, gone.StatusCode);
         Assert.Equal("File no longer available.", gone.Message);
      }
      // The key is reused by a new object after every version was purged: the old link must not read it.
      foreach (var version in await store.VersionsAsync(source, key, Ct)) await store.PurgeVersionAsync(source, key, version.Version, Ct);
      for (var i = 0; i < 2; i++) await store.PutAsync(source, key, ObjectStoreFixture.Content("other object " + i), ct: Ct);
      using (var call = fx.Call(fx.Requester))
         Assert.Equal(410, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.AttachmentAsync(secondLink, Ct))).StatusCode);
   }

   [Theory]
   [InlineData(null, "records/r1/quotation.pdf", "quotation.pdf")]
   [InlineData("Supplier quotation", "records/r1/quotation.pdf", "Supplier quotation.pdf")]
   [InlineData("Supplier quotation.PDF", "records/r1/quotation.pdf", "Supplier quotation.PDF")]
   [InlineData("Scan", "records/r1/scan", "Scan")]
   public void LinkedAttachmentName_AppendsTheObjectExtensionWhenMissing(string? name, string key, string expected) =>
      Assert.Equal(expected, ApprovalEngine.LinkName(name, key));

   [Fact]
   public async Task LinkedAttachments_CanBeRemovedFromVoidedRequestsWithoutTouchingObjectsOrUploads() {
      await using var storage = await ObjectStoreFixture.CreateAsync(database, Ct);
      var source = await storage.AddBucketAsync(Ct);
      var engineBucket = await storage.AddBucketAsync(Ct);
      await storage.NewContext().Buckets.Where(x => x.cStoreBucketName == engineBucket)
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cStoreBucketName, "approval-attachments"), Ct);
      var store = storage.NewStore();
      var a = await store.PutAsync(source, "files/a.pdf", ObjectStoreFixture.Content("a"), ct: Ct);
      var b = await store.PutAsync(source, "files/b.png", ObjectStoreFixture.Content("b"), ct: Ct);
      await using var fx = await Fixture.CreateAsync(database, Ct, store);
      using (var call = fx.Call(fx.Admin, admin: true)) {
         await call.Engine.SaveSignerSettingsAsync("Test System", new SystemDefinition().Steps
            .Select(x => new ApprovalSignerSetting(x.Name, false, fx.Decider, [])).ToArray(), Ct);
      }
      string request, uploaded, single;
      using (var call = fx.Call(fx.Requester)) {
         request = await call.Engine.RequestAsync("Test System", "relink", "Relinked files request", Ct);
         single = (await call.Engine.LinkAttachmentAsync(new(request, source, a.Id, a.Version, Name: "Contract"), Ct)).cApprovalRequestAttachmentId;
         var named = await call.Engine.LinkAttachmentAsync(new(request, source, b.Id, b.Version, Name: "Site photo"), Ct);
         Assert.Equal("Site photo.png", named.cApprovalRequestAttachmentName);
         Assert.Null(named.cApprovalRequestCommentId);
         await call.Engine.LinkAttachmentAsync(new(request, source, a.Id, a.Version), Ct);
         uploaded = (await call.Engine.AttachAsync(new(request, null, "upload.txt"), ObjectStoreFixture.Content("upload"), Ct)).cApprovalRequestAttachmentId;
      }
      using (var call = fx.Call(fx.Backup)) {
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RemoveLinkedAttachmentAsync(single, Ct))).StatusCode);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RemoveLinkedAttachmentsAsync(request, Ct))).StatusCode);
      }
      using (var call = fx.Call(fx.Requester)) {
         Assert.Equal(404, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RemoveLinkedAttachmentAsync(Ulid.NewUlid().ToString(), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.RemoveLinkedAttachmentAsync(uploaded, Ct))).StatusCode);
         await call.Engine.RemoveLinkedAttachmentAsync(single, Ct);
         await call.Engine.VoidAsync(request, "Approval restarted with new files", Ct);
         Assert.Equal(2, await call.Engine.RemoveLinkedAttachmentsAsync(request, Ct));
         Assert.Equal(0, await call.Engine.RemoveLinkedAttachmentsAsync(request, Ct));
         var remaining = await call.Core.ta_ApprovalRequestAttachments.Where(x => x.cApprovalRequestId == request).ToArrayAsync(Ct);
         Assert.Equal(uploaded, Assert.Single(remaining).cApprovalRequestAttachmentId);
      }
      Assert.Equal(2, (await store.ListAsync(source, ct: Ct)).Objects.Length);
      Assert.Equal("a", await ObjectStoreFixture.ReadAsync((await store.OpenAsync(source, "files/a.pdf", a.Version, Ct)).Content, Ct));
   }

   [Fact]
   public async Task BuiltInAccountsCanCommentWithoutBecomingApprovalSignersOrStoredUsers() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      string request;
      using (var call = fx.Call(fx.Requester)) {
         request = (await call.Engine.SubmitDataAsync(DataChange.Create(new Root { Text = "comment test" }), ct: Ct)).ApprovalRequestId;
         await call.Engine.CommentAsync(request, "Existing comment", Ct);
         // EnsureCreated uses a wider user key than the installation scripts; align this fixture column before adding the legacy constraint.
         await call.Core.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.ta_ApprovalRequestComment ALTER COLUMN cUserId nvarchar(450) NOT NULL; ALTER TABLE dbo.ta_ApprovalRequestComment ADD CONSTRAINT FK_ApprovalRequestComment_1 FOREIGN KEY (cUserId) REFERENCES dbo.ta_User(cUserId)", Ct);
         DirectoryInfo? root = new(AppContext.BaseDirectory);
         while (root is not null && !File.Exists(Path.Combine(root.FullName, "doc/sqlscript/mssql/updates/20261017-ApprovalSystemComments.sql"))) root = root.Parent;
         Assert.NotNull(root);
         var migration = await File.ReadAllTextAsync(Path.Combine(root.FullName, "doc/sqlscript/mssql/updates/20261017-ApprovalSystemComments.sql"), Ct);
         await call.Core.Database.ExecuteSqlRawAsync(migration, Ct);
         await call.Core.Database.ExecuteSqlRawAsync(migration, Ct);
         Assert.Equal(0, await call.Core.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.ta_ApprovalRequestComment') AND referenced_object_id=OBJECT_ID(N'dbo.ta_User')").SingleAsync(Ct));
         Assert.Equal(1, await call.Core.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.ta_ApprovalRequestComment') AND referenced_object_id=OBJECT_ID(N'dbo.ta_ApprovalRequest')").SingleAsync(Ct));
         Assert.Single(await call.Core.ta_ApprovalRequestComments.Where(x => x.cApprovalRequestId == request).ToArrayAsync(Ct));
      }
      foreach (var (id, account, debug) in new[] {
         (Defaults.DebuggerUserId, Defaults.DebuggerUserAccount, true), (Defaults.AdminUserId, Defaults.AdminUserAccount, false)
      }) {
         using var call = fx.Call(id, admin: true, debug: debug);
         await call.Engine.CommentAsync(request, "Comment from " + account, Ct);
         var detail = await call.Engine.DetailAsync(request, Ct);
         Assert.Contains(detail.Comments, x => x.cUserId == id && x.cApprovalRequestCommentText == "Comment from " + account);
         Assert.Equal(account, Assert.Single(detail.Users, x => x.UserId == id).Name);
         Assert.False(detail.CanDecide);
         Assert.False(await call.Core.ta_Users.AnyAsync(x => x.cUserId == id, Ct));
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.DecideAsync(new(request, true), Ct))).StatusCode);
         Assert.Equal(400, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.CommentAsync(request, new string('x', 1001), Ct))).StatusCode);
      }
      using (var call = fx.Call(Defaults.DebuggerUserId, admin: true))
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.CommentAsync(request, "Not a debug token", Ct))).StatusCode);
      using (var call = fx.Call(Defaults.AdminUserId))
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.CommentAsync(request, "Not an administrator", Ct))).StatusCode);
      using (var call = fx.Call(fx.Requester)) {
         await call.Core.ta_Users.Where(x => x.cUserId == fx.Requester).ExecuteUpdateAsync(s => s.SetProperty(x => x.cUserState, UserState.Inactive), Ct);
         Assert.Equal(403, (await Assert.ThrowsAsync<ActionException>(() => call.Engine.CommentAsync(request, "Inactive", Ct))).StatusCode);
      }
   }

   [Fact]
   public async Task ConcurrentSystemRequestsKeepOnlyOneActiveRequest() {
      await using var fx = await Fixture.CreateAsync(database, Ct);
      using (var call = fx.Call(fx.Admin, admin: true)) {
         await call.Engine.SaveSignerSettingsAsync("Test System", new SystemDefinition().Steps
            .Select(x => new ApprovalSignerSetting(x.Name, false, fx.Decider, [])).ToArray(), Ct);
      }
      async Task<bool> Submit() {
         using var call = fx.Call(fx.Requester);
         try { await call.Engine.RequestAsync("Test System", "concurrent", "Concurrent", Ct); return true; }
         catch (ActionException e) when (e.StatusCode == 409) { return false; }
      }
      var results = await Task.WhenAll(Submit(), Submit());
      Assert.Single(results, x => x);
      using var verify = fx.Call(fx.Requester);
      Assert.Single(await verify.Core.ta_ApprovalRequests.Where(x => x.cSubjectKey == "concurrent").ToArrayAsync(Ct));
   }

   internal sealed class Fixture(ServiceProvider provider, ApprovalRegistry registry) : IAsyncDisposable {
      private ServiceProvider Root => provider;
      public string Requester { get; } = Ulid.NewUlid().ToString();
      public string Decider { get; } = Ulid.NewUlid().ToString();
      public string Backup { get; } = Ulid.NewUlid().ToString();
      public string Admin { get; } = Ulid.NewUlid().ToString();
      public static async Task<Fixture> CreateAsync(SqlServerDatabase database, CancellationToken ct, IObjectStore? store = null) {
         var coreConnection = await database.CreateExtraDatabaseAsync(ct);
         var moduleConnection = await database.CreateExtraDatabaseAsync(ct);
         var fixture = Build(o => o.UseSqlServer(coreConnection).AddInterceptors(ApprovalDatabaseSwitch.Instance),
            o => o.UseSqlServer(moduleConnection).AddInterceptors(ApprovalDatabaseSwitch.Instance), store);
         using var scope = fixture.Root.CreateScope();
         var core = scope.ServiceProvider.GetRequiredService<ApiCoreContext>();
         await core.Database.EnsureCreatedAsync(ct);
         await scope.ServiceProvider.GetRequiredService<ModuleContext>().Database.EnsureCreatedAsync(ct);
         fixture.AddUsers(core);
         await core.SaveChangesAsync(ct);
         return fixture;
      }

      /// <summary>The same fixture on MySQL: the core database comes from the real scripts, the module's from its model.</summary>
      public static async Task<Fixture> CreateOnMySqlAsync(MySqlEngineDatabase database, CancellationToken ct) {
         var coreConnection = await database.CreateFullAsync(ct);
         var moduleConnection = await database.CreateEmptyAsync(ct);
         var fixture = Build(o => o.UseEmProvider(DatabaseProvider.MySql, coreConnection), o => o.UseEmProvider(DatabaseProvider.MySql, moduleConnection), null);
         using var scope = fixture.Root.CreateScope();
         var core = scope.ServiceProvider.GetRequiredService<ApiCoreContext>();
         await scope.ServiceProvider.GetRequiredService<ModuleContext>().Database.EnsureCreatedAsync(ct);
         // The users of this fixture have no contact; the real schema enforces that link, the tests here do not need it.
         await core.Database.OpenConnectionAsync(ct);
         await core.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS = 0", ct);
         fixture.AddUsers(core);
         await core.SaveChangesAsync(ct);
         await core.Database.ExecuteSqlRawAsync("SET FOREIGN_KEY_CHECKS = 1", ct);
         await core.Database.CloseConnectionAsync();
         return fixture;
      }

      private static Fixture Build(Action<DbContextOptionsBuilder> core, Action<DbContextOptionsBuilder> module, IObjectStore? store) {
         var services = new ServiceCollection().AddLogging();
         if (store is not null) services.AddSingleton(store);
         if (store is ObjectStore objectStore) services.AddSingleton(objectStore.Db);
         services.AddDbContext<ApiCoreContext>(core);
         services.AddDbContext<ModuleContext>(module);
         services.AddSingleton<RootDefinition>(); services.AddScoped<ChildDefinition>(); services.AddScoped<DynamicHandler>();
         var provider = services.BuildServiceProvider();
         var registry = new ApprovalRegistry([new(typeof(RootDefinition), typeof(Root), null), new(typeof(ChildDefinition), typeof(Child), typeof(Root))],
            [new(typeof(SystemDefinition), new SystemDefinition(), new SystemHandlerAdapter<SystemDefinition, string, DynamicHandler>())], [typeof(ModuleContext)], _ => { });
         registry.Initialize(provider);
         return new Fixture(provider, registry);
      }

      private void AddUsers(ApiCoreContext core) {
         foreach (var id in new[] { Requester, Decider, Backup, Admin })
            core.ta_Users.Add(new ta_User { cUserId = id, cUserAccount = id, cContactId = id, cUserState = UserState.Active, datestamp = DateTime.Now, ustamp = DateTime.Now });
      }
      public void SetBatchPolicy(bool allow) => ((SystemDefinition)registry.System("Test System").Definition).AllowBatchSign = allow;
      public void SetDataBatchPolicy(bool allow) => provider.GetRequiredService<RootDefinition>().AllowBatchSign = allow;
      public Call Call(string userId, bool decide = false, bool admin = false, bool debug = false) => new(provider.CreateScope(), registry,
         new ActionRequest { cUserId = userId, IsAdmin = admin, Source = debug ? CallerSource.DebugToken : CallerSource.AccessToken,
            Claims = decide ? [new ClaimAction { ModuleName = "Test", Name = "Decide" }] : [] });
      public ValueTask DisposeAsync() => provider.DisposeAsync();
   }
   internal sealed class Call : IDisposable {
      private readonly IServiceScope _scope;
      public Call(IServiceScope scope, ApprovalRegistry registry, ActionRequest caller) {
         _scope = scope; Core = scope.ServiceProvider.GetRequiredService<ApiCoreContext>(); Module = scope.ServiceProvider.GetRequiredService<ModuleContext>();
         Engine = new ApprovalEngine(Core, registry, scope.ServiceProvider, caller, NullLogger<ApprovalEngine>.Instance);
      }
      public IServiceProvider Services => _scope.ServiceProvider;
      public ApiCoreContext Core { get; }
      public ModuleContext Module { get; }
      public ApprovalEngine Engine { get; }
      public void Dispose() => _scope.Dispose();
   }
   public sealed class Root { public string RootId { get; set; } = ""; public string Text { get; set; } = ""; public bool Deleted { get; set; } public DateTime? DeletedAt { get; set; } }
   public sealed class Child { public string ChildId { get; set; } = ""; public string RootId { get; set; } = ""; public string Text { get; set; } = ""; }
   public sealed class ModuleContext(DbContextOptions<ModuleContext> options) : EmDbContext(options) {
      public DbSet<Root> Roots => Set<Root>(); public DbSet<Child> Children => Set<Child>();
      protected override void OnModelCreating(ModelBuilder b) { b.Entity<Root>().HasKey(x => x.RootId); b.Entity<Child>().HasKey(x => x.ChildId); b.Entity<Child>().HasOne<Root>().WithMany().HasForeignKey(x => x.RootId); }
   }
   [Approval("Test Data")]
   public sealed class RootDefinition : IEmApprovalData<Root> {
      public bool AllowBatchSign { get; set; } = true;
      public string[] KeyColumns => [nameof(Root.RootId)]; public string[] TrackedColumns => [nameof(Root.Text)];
      public ApprovalDeleteMode DeleteMode => ApprovalDeleteMode.Soft;
      public string DeleteStateColumn => nameof(Root.Deleted); public string DeleteStampColumn => nameof(Root.DeletedAt);
      public bool CanView(ActionRequest caller) => true;
      public bool CanDecide(ActionRequest caller) => caller.Claims.Any(x => x.Name == "Decide");
      public Task CreateKeyAsync(Root row, IEmApprovalDataContext context, CancellationToken ct = default) { row.RootId = Ulid.NewUlid().ToString(); return Task.CompletedTask; }
   }
   public sealed class ChildDefinition : IEmApprovalDataChild<Child, Root> {
      public string[] KeyColumns => [nameof(Child.ChildId)]; public string[] TrackedColumns => [nameof(Child.Text)]; public string[] ForeignKeyColumns => [nameof(Child.RootId)];
      public ApprovalDeleteMode DeleteMode => ApprovalDeleteMode.Hard;
      public Task CreateKeyAsync(Child row, IEmApprovalDataContext context, CancellationToken ct = default) { row.ChildId = Ulid.NewUlid().ToString(); return Task.CompletedTask; }
   }
   [Approval("Test System")]
   public sealed class SystemDefinition : IEmApprovalSystem<string> {
      public bool AllowBatchSign { get; set; } = true; public IReadOnlyList<ApprovalSystemStep> Steps => [new(1, "Prepared"), new(2, "Check A"), new(2, "Check B"), new(3, "Finish")];
      public IReadOnlyList<ApprovalAlternateSet> AlternateSets => [new("Urgent", "Urgent route", "Shorter route for urgent requests.")];
   }
   public sealed class DynamicHandler : IEmApprovalSystemHandler<SystemDefinition, string> {
      public Task<ApprovalDynamicSigner?> ResolveDynamicSignerAsync(ApprovalSystemStep step, string key, ActionRequest requester, CancellationToken ct = default) =>
         Task.FromResult(key == "missing" ? null : new ApprovalDynamicSigner(requester.RequireUserId(), true));
   }
}
