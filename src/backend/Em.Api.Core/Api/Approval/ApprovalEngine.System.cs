using System.Data;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Em.Api.Core.Approval;

internal sealed partial class ApprovalEngine {
   private const int MinimumSystemSummary = 10;
   public Task<string> RequestAsync(string name, string subjectKey, string summary, CancellationToken ct = default) =>
      RequestAsync(name, subjectKey, summary, null, ct);
   public Task<string> RequestAsync(string name, string subjectKey, string summary, string? subSummary, CancellationToken ct = default) =>
      RequestAsync(name, subjectKey, summary, subSummary, null, ct);
   public async Task<string> RequestAsync(string name, string subjectKey, string summary, string? subSummary, string? set, CancellationToken ct = default) {
      var user = await RealUserAsync(ct); registry.System(name);
      await using var transaction = await db.Database.BeginTransactionAsync(ct);
      try {
         var request = await BuildSystemAsync(name, subjectKey, summary, subSummary, set, user, ct);
         await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
         await NotifySystemFinishedAsync(request, ct);
         return request.cApprovalRequestId;
      }
      catch (DbUpdateException e) when (EmDbErrors.IsUniqueConflict(e)) {
         await transaction.RollbackAsync(CancellationToken.None); db.ChangeTracker.Clear();
         throw new ActionException("This subject already has a System approval request. Open it or reinstate it.", 409);
      }
      catch {
         await transaction.RollbackAsync(CancellationToken.None); db.ChangeTracker.Clear(); throw;
      }
   }
   private async Task<ta_ApprovalRequest> BuildSystemAsync(string name, string subjectKey, string summary, string? subSummary, string? set, string user, CancellationToken ct) {
      var registration = registry.System(name);
      var alternate = FindSet(registration.Definition, name, set);
      RequireText(subjectKey, "Subject key", 400);
      summary = summary?.Trim() ?? string.Empty;
      if (summary.Length is < MinimumSystemSummary or > 400)
         throw new ActionException($"Summary must contain {MinimumSystemSummary} to 400 characters.", 400);
      subSummary = string.IsNullOrWhiteSpace(subSummary) ? null : subSummary.Trim();
      OptionalText(subSummary, "Sub-summary", 400);
      if (await db.ta_ApprovalRequests.AnyAsync(x => x.cApprovalRequestKind == ApprovalKind.System &&
          x.cApprovalName == name && x.cSubjectKey == subjectKey && x.cApprovalRequestStage >= ApprovalStage.Rejected, ct))
         throw new ActionException("This subject already has a System approval request. Open it or reinstate it.", 409);
      var settings = await db.ta_ApprovalSignerSettings.Where(x => x.cApprovalName == name).ToArrayAsync(ct);
      var settingIds = settings.Select(x => x.cApprovalSignerSettingId).ToArray();
      var backups = await db.ta_ApprovalSignerSettingBackups.Where(x => settingIds.Contains(x.cApprovalSignerSettingId))
         .OrderBy(x => x.cApprovalSignerSettingBackupOrder).ToArrayAsync(ct);
      var alts = alternate is null ? [] : await db.ta_ApprovalSignerSettingAlts
         .Where(x => settingIds.Contains(x.cApprovalSignerSettingId) && x.cApprovalSignerSettingAltSet == alternate.Name).ToArrayAsync(ct);
      var altIds = alts.Select(x => x.cApprovalSignerSettingAltId).ToArray();
      var altBackups = alternate is null ? [] : await db.ta_ApprovalSignerSettingAltBackups.Where(x => altIds.Contains(x.cApprovalSignerSettingAltId))
         .OrderBy(x => x.cApprovalSignerSettingAltBackupOrder).ToArrayAsync(ct);
      // Resolves every step to the signer of the requested set before anything is written.
      var plan = registration.Definition.Steps.OrderBy(x => x.Level).Select(declaration => {
         var setting = settings.SingleOrDefault(x => x.cApprovalSignerSettingStep == declaration.Name);
         if (alternate is null) {
            if (setting is null) throw new ActionException($"Approval '{name}', step '{declaration.Name}' has no signer. Configure it in System Approval Editor.", 409);
            return (declaration, Skip: false, Dynamic: setting.cApprovalSignerSettingDynamic, setting.cUserId,
               Backups: backups.Where(x => x.cApprovalSignerSettingId == setting.cApprovalSignerSettingId).Select(x => x.cUserId).ToArray());
         }
         var alt = setting is null ? null : alts.SingleOrDefault(x => x.cApprovalSignerSettingId == setting.cApprovalSignerSettingId);
         if (alt is null) throw new ActionException($"Approval '{name}', set '{alternate.Title}', step '{declaration.Name}' has no signer. Configure it in System Approval Editor.", 409);
         return (declaration, Skip: alt.cApprovalSignerSettingAltSkip, Dynamic: alt.cApprovalSignerSettingAltDynamic, alt.cUserId,
            Backups: altBackups.Where(x => x.cApprovalSignerSettingAltId == alt.cApprovalSignerSettingAltId).Select(x => x.cUserId).ToArray());
      }).ToArray();
      var request = NewRequest(ApprovalKind.System, name, subjectKey, summary, user);
      request.cSubSummary = subSummary;
      request.cApprovalRequestSet = alternate?.Name;
      var steps = new List<ta_ApprovalRequestStep>();
      var firstLevel = plan.Where(x => !x.Skip).Select(x => (int?)x.declaration.Level).Min() ?? 0;
      foreach (var (declaration, skip, isDynamic, configured, configuredBackups) in plan) {
         if (skip) {
            var skipped = new ta_ApprovalRequestStep {
               cApprovalRequestStepId = Id(), cApprovalRequestId = request.cApprovalRequestId,
               cApprovalRequestStepLevel = declaration.Level, cApprovalRequestStepOrder = steps.Count,
               cApprovalRequestStepName = declaration.Name, cApprovalRequestStepKind = ApprovalStepKind.Skip,
               cApprovalRequestStepStage = ApprovalStepStatus.Skipped, datestamp = DateTime.Now, ustamp = DateTime.Now
            };
            steps.Add(skipped); db.ta_ApprovalRequestSteps.Add(skipped);
            continue;
         }
         ApprovalDynamicSigner? dynamic = null;
         if (isDynamic) {
            dynamic = registration.Handler is null ? null : await registration.Handler.ResolveAsync(services, declaration, subjectKey, caller, ct);
            if (dynamic is null || !await IsActiveAsync(dynamic.UserId, ct))
               throw new ActionException($"Approval '{name}', step '{declaration.Name}' has an unresolved Dynamic Signer. The module handler must supply one active user.", 409);
         }
         var primary = dynamic?.UserId ?? configured;
         if (primary is null || !await IsActiveAsync(primary, ct))
            throw new ActionException($"Approval '{name}', step '{declaration.Name}' has no active primary signer.", 409);
         if (dynamic?.SignImmediately == true && (primary != user || declaration.Level != firstLevel))
            throw new ActionException($"Approval '{name}', step '{declaration.Name}' can sign immediately only for its requester in the first level.", 409);
         var step = new ta_ApprovalRequestStep {
            cApprovalRequestStepId = Id(), cApprovalRequestId = request.cApprovalRequestId,
            cApprovalRequestStepLevel = declaration.Level, cApprovalRequestStepOrder = steps.Count,
            cApprovalRequestStepName = declaration.Name,
            cApprovalRequestStepKind = isDynamic ? ApprovalStepKind.Dynamic : ApprovalStepKind.User,
            cApprovalRequestStepStage = dynamic?.SignImmediately == true ? ApprovalStepStatus.Approved : ApprovalStepStatus.Waiting,
            datestamp = DateTime.Now, ustamp = DateTime.Now
         };
         steps.Add(step); db.ta_ApprovalRequestSteps.Add(step);
         void Candidate(string id, bool backup, int order) => db.ta_ApprovalRequestStepCandidates.Add(new ta_ApprovalRequestStepCandidate {
            cApprovalRequestStepCandidateId = Id(), cApprovalRequestStepId = step.cApprovalRequestStepId,
            cUserId = id, cApprovalRequestStepCandidateBackup = backup, cApprovalRequestStepCandidateOrder = order,
            datestamp = DateTime.Now, ustamp = DateTime.Now
         });
         Candidate(primary, false, 0);
         var order = 1;
         foreach (var backup in configuredBackups.Where(x => x != primary))
            Candidate(backup, true, order++);
         if (dynamic?.SignImmediately == true) await SignatureAsync(request, step.cApprovalRequestStepId, user, true, null, false, false, ct);
      }
      Advance(request, steps);
      return request;
   }
   /// <summary>Resolves a requested set name to its declaration; null or blank means the main set.</summary>
   private static ApprovalAlternateSet? FindSet(IEmApprovalSystem definition, string name, string? set) {
      if (string.IsNullOrWhiteSpace(set)) return null;
      return (definition.AlternateSets ?? []).SingleOrDefault(x => string.Equals(x.Name, set.Trim(), StringComparison.OrdinalIgnoreCase))
         ?? throw new ActionException($"Approval '{name}' does not declare the alternate signer set '{set.Trim()}'.", 400);
   }
   private Task<bool> IsActiveAsync(string id, CancellationToken ct) => db.ta_Users.AnyAsync(x => x.cUserId == id && x.cUserState == UserState.Active, ct);
   private static void Advance(ta_ApprovalRequest request, IEnumerable<ta_ApprovalRequestStep> steps) {
      var remaining = steps.Where(x => x.cApprovalRequestStepStage == ApprovalStepStatus.Waiting).Select(x => (int?)x.cApprovalRequestStepLevel).Min();
      if (remaining is null) Complete(request, true);
      else { request.cApprovalRequestLevel = remaining.Value; request.ustamp = DateTime.Now; }
   }
   private Task<ApprovalDecisionResult> DecideSystemAsync(ApprovalDecision decision, string user, CancellationToken ct) =>
      DecideSystemTransactionAsync(decision.RequestId, [decision.StepId!], user, decision.Approve, decision.Note, ct);
   private Task<ApprovalDecisionResult> DecideSystemBatchAsync(string id, string[] steps, string user, string? note, CancellationToken ct) =>
      DecideSystemTransactionAsync(id, steps, user, true, note, ct);
   private async Task<ApprovalDecisionResult> DecideSystemTransactionAsync(string id, string[] stepIds, string user, bool approve, string? note, CancellationToken ct) {
      ta_ApprovalRequest request;
      await using (var transaction = await db.Database.BeginTransactionAsync(ct)) {
         request = await LoadAsync(id, true, ct);
         if (request.cApprovalRequestStage != ApprovalStage.Pending) throw new ActionException("This request is no longer pending.", 409);
         var steps = await db.ta_ApprovalRequestSteps.AsTracking().Where(x => x.cApprovalRequestId == request.cApprovalRequestId).ToArrayAsync(ct);
         foreach (var stepId in stepIds) {
            var step = steps.SingleOrDefault(x => x.cApprovalRequestStepId == stepId) ?? throw new ActionException("Choose a step of this request.", 400);
            if (step.cApprovalRequestStepLevel != request.cApprovalRequestLevel || step.cApprovalRequestStepStage != ApprovalStepStatus.Waiting)
               throw new ActionException("The selected step is not active.", 409);
            var candidate = await db.ta_ApprovalRequestStepCandidates.SingleOrDefaultAsync(x => x.cApprovalRequestStepId == step.cApprovalRequestStepId && x.cUserId == user, ct);
            if (candidate is null && !caller.IsAdmin) throw new ActionException("You are not a candidate for this active step.", 403);
            step.cApprovalRequestStepStage = approve ? ApprovalStepStatus.Approved : ApprovalStepStatus.Rejected;
            step.ustamp = DateTime.Now;
            await SignatureAsync(request, step.cApprovalRequestStepId, user, approve, note,
               caller.IsAdmin && candidate is null, candidate?.cApprovalRequestStepCandidateBackup == true, ct);
         }
         if (approve) Advance(request, steps); else Complete(request, false);
         await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
      }
      await NotifySystemFinishedAsync(request, ct);
      return new ApprovalDecisionResult(true);
   }
   private async Task NotifySystemFinishedAsync(ta_ApprovalRequest request, CancellationToken ct) {
      if (request.cApprovalRequestStage is not (ApprovalStage.Approved or ApprovalStage.Rejected)) return;
      var handler = registry.System(request.cApprovalName).Handler;
      if (handler is null) return;
      try { await handler.FinishAsync(services, request.cApprovalRequestId, request.cSubjectKey!, request.cApprovalRequestStage == ApprovalStage.Approved, ct); }
      catch (Exception e) { logger.LogError(e, "Approval handler failed after commit for {RequestId}.", request.cApprovalRequestId); }
   }
   public async Task VoidAsync(string requestId, string reason, CancellationToken ct = default) {
      var user = await RealUserAsync(ct); reason = ValidateVoidReason(reason);
      await using var transaction = await db.Database.BeginTransactionAsync(ct);
      var request = await LoadAsync(requestId, true, ct);
      Void(request, user, reason);
      await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
   }
   private void Void(ta_ApprovalRequest request, string user, string reason) {
      if (!CanVoid(request)) throw new ActionException("You cannot void this System approval request.", 403);
      if (request.cApprovalRequestStage < ApprovalStage.Rejected) throw new ActionException("This request is already void.", 409);
      request.cApprovalRequestStage = request.cApprovalRequestStage == ApprovalStage.Pending ? ApprovalStage.Cancelled : ApprovalStage.ReinstatedAfterFinish;
      request.ustamp = DateTime.Now; AddComment(request.cApprovalRequestId, user, $"Voided: {reason}");
   }
   public async Task<string> ReinstateAsync(string requestId, string summary, string reason, CancellationToken ct = default) {
      var user = await RealUserAsync(ct); reason = ValidateVoidReason(reason);
      ta_ApprovalRequest replacement;
      await using (var transaction = await db.Database.BeginTransactionAsync(ct)) {
         var old = await LoadAsync(requestId, true, ct);
         if (old.cApprovalRequestKind != ApprovalKind.System) throw new ActionException("Only System approvals support reinstate.", 400);
         Void(old, user, reason);
         await db.SaveChangesAsync(ct);
         replacement = await BuildSystemAsync(old.cApprovalName, old.cSubjectKey!, summary, old.cSubSummary, old.cApprovalRequestSet, user, ct);
         replacement.cReinstateOf = old.cApprovalRequestId;
         await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
      }
      await NotifySystemFinishedAsync(replacement, ct);
      return replacement.cApprovalRequestId;
   }
   public async Task<ta_ApprovalRequest?> FindByKeyAsync(string name, string subjectKey, CancellationToken ct = default) {
      registry.System(name); caller.RequireUserId();
      var request = await db.ta_ApprovalRequests.SingleOrDefaultAsync(x => x.cApprovalRequestKind == ApprovalKind.System &&
         x.cApprovalName == name && x.cSubjectKey == subjectKey && x.cApprovalRequestStage >= ApprovalStage.Rejected, ct);
      if (request is not null && !await CanViewAsync(request, ct)) throw new ActionException("You cannot view this approval request.", 403);
      return request;
   }
   private void RequireSignerSettings() {
      caller.RequireUserId();
      if (!caller.IsDebugRequest && !ApprovalAccess.HoldsClaim(caller, new ClaimAction { ModuleName = "Administrative Tools", Name = "Approval Signer Settings" }))
         throw new ActionException("Approval Signer Settings is required.", 403);
   }
   internal async Task<ApprovalSignerSettings> SignerSettingsAsync(string name, CancellationToken ct) {
      RequireSignerSettings(); var definition = registry.System(name).Definition;
      var rows = await db.ta_ApprovalSignerSettings.Where(x => x.cApprovalName == name).ToArrayAsync(ct);
      var ids = rows.Select(x => x.cApprovalSignerSettingId).ToArray();
      var backups = await db.ta_ApprovalSignerSettingBackups.Where(x => ids.Contains(x.cApprovalSignerSettingId)).OrderBy(x => x.cApprovalSignerSettingBackupOrder).ToArrayAsync(ct);
      var users = await db.ta_Users.OrderBy(x => x.cUserAccount).Select(x => new ApprovalSignerUser(x.cUserId, x.cUserAccount, x.cUserState == UserState.Active)).ToArrayAsync(ct);
      var sets = (definition.AlternateSets ?? []).ToArray();
      var alternates = Array.Empty<ApprovalSignerSettingAlt>();
      if (sets.Length > 0) {
         var declared = sets.Select(x => x.Name).ToArray();
         var alts = await db.ta_ApprovalSignerSettingAlts.Where(x => ids.Contains(x.cApprovalSignerSettingId) && declared.Contains(x.cApprovalSignerSettingAltSet)).ToArrayAsync(ct);
         var altIds = alts.Select(x => x.cApprovalSignerSettingAltId).ToArray();
         var altBackups = await db.ta_ApprovalSignerSettingAltBackups.Where(x => altIds.Contains(x.cApprovalSignerSettingAltId)).OrderBy(x => x.cApprovalSignerSettingAltBackupOrder).ToArrayAsync(ct);
         alternates = alts.Join(rows, a => a.cApprovalSignerSettingId, r => r.cApprovalSignerSettingId, (a, r) => new ApprovalSignerSettingAlt(
            sets.First(s => string.Equals(s.Name, a.cApprovalSignerSettingAltSet, StringComparison.OrdinalIgnoreCase)).Name, r.cApprovalSignerSettingStep,
            a.cApprovalSignerSettingAltDynamic, a.cApprovalSignerSettingAltSkip, a.cUserId,
            altBackups.Where(b => b.cApprovalSignerSettingAltId == a.cApprovalSignerSettingAltId).Select(b => b.cUserId).ToArray())).ToArray();
      }
      return new ApprovalSignerSettings(name, definition.Steps.ToArray(), rows.Select(x => new ApprovalSignerSetting(x.cApprovalSignerSettingStep,
         x.cApprovalSignerSettingDynamic, x.cUserId, backups.Where(b => b.cApprovalSignerSettingId == x.cApprovalSignerSettingId).Select(b => b.cUserId).ToArray())).ToArray(), users,
         sets, alternates);
   }
   /// <summary>Saves the main set; existing alternate set rows are kept.</summary>
   internal Task SaveSignerSettingsAsync(string name, ApprovalSignerSetting[] settings, CancellationToken ct) =>
      SaveSignerSettingsAsync(name, settings, null, ct);
   /// <summary>
   /// Saves the main set and, when <paramref name="alternates"/> is not null, replaces every alternate set row.
   /// Main rows are updated in place so the alternate rows that hang on them survive a main-only save.
   /// </summary>
   internal async Task SaveSignerSettingsAsync(string name, ApprovalSignerSetting[] settings, ApprovalSignerSettingAlt[]? alternates, CancellationToken ct) {
      RequireSignerSettings(); var definition = registry.System(name).Definition;
      settings ??= [];
      if (settings.Length != definition.Steps.Count || !settings.Select(x => x.StepName).Order().SequenceEqual(definition.Steps.Select(x => x.Name).Order()))
         throw new ActionException("Provide exactly one setting for every declared step.", 400);
      foreach (var setting in settings) {
         if (setting.Dynamic ? setting.UserId is not null : string.IsNullOrWhiteSpace(setting.UserId))
            throw new ActionException($"Step '{setting.StepName}' requires exactly one primary user or Dynamic Signer.", 400);
         await RequireSignersAsync(setting.UserId, setting.Backups ?? [], ct);
      }
      var sets = (definition.AlternateSets ?? []).ToArray();
      var normalized = new List<ApprovalSignerSettingAlt>();
      foreach (var alt in alternates ?? []) {
         var set = sets.SingleOrDefault(x => string.Equals(x.Name, alt.Set, StringComparison.OrdinalIgnoreCase))
            ?? throw new ActionException($"Approval '{name}' does not declare the alternate signer set '{alt.Set}'.", 400);
         if (definition.Steps.All(x => x.Name != alt.StepName)) throw new ActionException($"Step '{alt.StepName}' is not declared.", 400);
         if (normalized.Any(x => x.Set == set.Name && x.StepName == alt.StepName))
            throw new ActionException($"Set '{set.Title}', step '{alt.StepName}' is provided more than once.", 400);
         var backups = alt.Backups ?? [];
         if (alt.Skip) {
            if (alt.Dynamic || alt.UserId is not null || backups.Length > 0)
               throw new ActionException($"Set '{set.Title}', step '{alt.StepName}': Skip has no signer and no backups.", 400);
         } else {
            if (alt.Dynamic ? alt.UserId is not null : string.IsNullOrWhiteSpace(alt.UserId))
               throw new ActionException($"Set '{set.Title}', step '{alt.StepName}' requires exactly one primary user, Dynamic Signer or Skip.", 400);
            await RequireSignersAsync(alt.UserId, backups, ct);
         }
         normalized.Add(alt with { Set = set.Name, Backups = backups });
      }
      await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
      var old = await db.ta_ApprovalSignerSettings.AsTracking().Where(x => x.cApprovalName == name).ToArrayAsync(ct);
      var ids = old.Select(x => x.cApprovalSignerSettingId).ToArray();
      await db.ta_ApprovalSignerSettingBackups.Where(x => ids.Contains(x.cApprovalSignerSettingId)).ExecuteDeleteAsync(ct);
      // Steps no longer declared lose their alternate rows with them; with a full save every alternate row is replaced.
      var stale = old.Where(x => settings.All(s => s.StepName != x.cApprovalSignerSettingStep)).Select(x => x.cApprovalSignerSettingId).ToArray();
      var altScope = alternates is null ? stale : ids;
      var altScopeIds = await db.ta_ApprovalSignerSettingAlts.Where(x => altScope.Contains(x.cApprovalSignerSettingId)).Select(x => x.cApprovalSignerSettingAltId).ToArrayAsync(ct);
      await db.ta_ApprovalSignerSettingAltBackups.Where(x => altScopeIds.Contains(x.cApprovalSignerSettingAltId)).ExecuteDeleteAsync(ct);
      await db.ta_ApprovalSignerSettingAlts.Where(x => altScopeIds.Contains(x.cApprovalSignerSettingAltId)).ExecuteDeleteAsync(ct);
      db.ta_ApprovalSignerSettings.RemoveRange(old.Where(x => stale.Contains(x.cApprovalSignerSettingId)));
      var stepIds = new Dictionary<string, string>();
      foreach (var setting in settings) {
         var row = old.SingleOrDefault(x => x.cApprovalSignerSettingStep == setting.StepName);
         if (row is null) {
            row = new ta_ApprovalSignerSetting { cApprovalSignerSettingId = Id(), cApprovalName = name, cApprovalSignerSettingStep = setting.StepName, datestamp = DateTime.Now };
            db.ta_ApprovalSignerSettings.Add(row);
         }
         row.cApprovalSignerSettingDynamic = setting.Dynamic; row.cUserId = setting.UserId; row.ustamp = DateTime.Now;
         stepIds[setting.StepName] = row.cApprovalSignerSettingId;
         foreach (var (user, order) in (setting.Backups ?? []).Select((u, i) => (u, i))) db.ta_ApprovalSignerSettingBackups.Add(new ta_ApprovalSignerSettingBackup {
            cApprovalSignerSettingBackupId = Id(), cApprovalSignerSettingId = row.cApprovalSignerSettingId, cUserId = user,
            cApprovalSignerSettingBackupOrder = order, datestamp = DateTime.Now, ustamp = DateTime.Now
         });
      }
      foreach (var alt in normalized) {
         var id = Id();
         db.ta_ApprovalSignerSettingAlts.Add(new ta_ApprovalSignerSettingAlt {
            cApprovalSignerSettingAltId = id, cApprovalSignerSettingId = stepIds[alt.StepName], cApprovalSignerSettingAltSet = alt.Set,
            cApprovalSignerSettingAltDynamic = alt.Dynamic, cApprovalSignerSettingAltSkip = alt.Skip, cUserId = alt.UserId,
            datestamp = DateTime.Now, ustamp = DateTime.Now
         });
         foreach (var (user, order) in alt.Backups.Select((u, i) => (u, i))) db.ta_ApprovalSignerSettingAltBackups.Add(new ta_ApprovalSignerSettingAltBackup {
            cApprovalSignerSettingAltBackupId = Id(), cApprovalSignerSettingAltId = id, cUserId = user,
            cApprovalSignerSettingAltBackupOrder = order, datestamp = DateTime.Now, ustamp = DateTime.Now
         });
      }
      await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
   }
   private async Task RequireSignersAsync(string? primary, string[] backups, CancellationToken ct) {
      if (backups.Distinct().Count() != backups.Length || (primary is not null && backups.Contains(primary)))
         throw new ActionException("Backups must be distinct from each other and from the primary signer.", 400);
      foreach (var user in backups.Concat(primary is null ? [] : new[] { primary }))
         if (!await IsActiveAsync(user, ct)) throw new ActionException($"Signer '{user}' is not active.", 400);
   }
}
