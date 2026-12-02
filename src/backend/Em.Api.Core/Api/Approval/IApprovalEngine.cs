using Em.Api.Core.Models;
namespace Em.Api.Core.Approval;
/// <summary>Module entry point for deferred Data changes and server-built System requests.</summary>
public interface IApprovalEngine {
   /// <summary>Submits one Data tree, or applies it atomically for a caller who may decide it.</summary>
   Task<ApprovalSubmitResult> SubmitDataAsync(DataChange root, string? note = null, CancellationToken ct = default);
   /// <summary>Requests a System flow with a one-line summary of at least 10 characters.</summary>
   Task<string> RequestAsync(string name, string subjectKey, string summary, CancellationToken ct = default);
   /// <summary>
   /// Requests a System flow from its registered definition and current signer settings. The summary needs at
   /// least 10 characters; an empty sub-summary shows the summary on a single line.
   /// </summary>
   Task<string> RequestAsync(string name, string subjectKey, string summary, string? subSummary, CancellationToken ct = default);
   /// <summary>Voids a System request without altering its signature history.</summary>
   Task VoidAsync(string requestId, string reason, CancellationToken ct = default);
   /// <summary>Rebuilds the System flow and links a new request to the voided predecessor.</summary>
   Task<string> ReinstateAsync(string requestId, string summary, string reason, CancellationToken ct = default);
   /// <summary>Finds the System request occupying a subject for recovery after a module save fails.</summary>
   Task<ta_ApprovalRequest?> FindByKeyAsync(string name, string subjectKey, CancellationToken ct = default);
   /// <summary>
   /// Links one version of an object that already exists in object storage to a request as an attachment,
   /// without copying it. The version is locked: signers always read that version, and a read fails with
   /// 410 once it was purged or the object was replaced. The engine never deletes the linked object.
   /// </summary>
   /// <remarks>
   /// Server-side only; there is no HTTP action for linking. The caller must be able to view the request, and
   /// the module is responsible for checking that the object belongs to the record the request is about.
   /// Failures are <see cref="Em.Shared.ActionException"/>: 400 for invalid input or a delete marker, 403 without
   /// access to the request, 404 for an unknown bucket, object or version and 409 when object storage is not enabled.
   /// </remarks>
   Task<ta_ApprovalRequestAttachment> LinkAttachmentAsync(ApprovalAttachmentLink link, CancellationToken ct = default);
}

/// <summary>An existing object storage version to link to an approval request as an attachment.</summary>
/// <param name="RequestId">The approval request.</param>
/// <param name="Bucket">Bucket name of the object.</param>
/// <param name="ObjectId">Object id in object storage (<see cref="StoreObjectInfo.Id"/>).</param>
/// <param name="Version">The version to lock; it must hold content, not a delete marker.</param>
/// <param name="Name">Displayed file name; <c>null</c> uses the last segment of the object key.</param>
/// <param name="CommentId">Optional comment of the same request the attachment belongs to.</param>
public sealed record ApprovalAttachmentLink(string RequestId, string Bucket, string ObjectId, int Version,
   string? Name = null, string? CommentId = null);
