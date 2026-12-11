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
   /// <summary>
   /// Requests a System flow with the signers of one alternate signer set declared by the definition. A null or
   /// blank set uses the main set. The set name comes from the module's own logic, never from client input.
   /// Fails with 400 for an undeclared set and 409 when a step of the set has no signer configured.
   /// </summary>
   Task<string> RequestAsync(string name, string subjectKey, string summary, string? subSummary, string? set, CancellationToken ct = default);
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
   /// <summary>
   /// Removes one linked attachment from its request, also when the request is voided. Only the link row is
   /// deleted; the object in object storage is never touched.
   /// </summary>
   /// <remarks>
   /// Server-side only. The caller must be able to view the request. Returns 404 for an unknown attachment and
   /// 400 for an uploaded attachment, which is not a link.
   /// </remarks>
   Task RemoveLinkedAttachmentAsync(string attachmentId, CancellationToken ct = default);
   /// <summary>
   /// Removes every linked attachment of one request, for example a voided request before its files are linked
   /// again to the reinstated one. Uploaded attachments stay; linked objects are never deleted.
   /// </summary>
   /// <returns>The number of links removed.</returns>
   Task<int> RemoveLinkedAttachmentsAsync(string requestId, CancellationToken ct = default);
}

/// <summary>An existing object storage version to link to an approval request as an attachment.</summary>
/// <param name="RequestId">The approval request.</param>
/// <param name="Bucket">Bucket name of the object.</param>
/// <param name="ObjectId">Object id in object storage (<see cref="StoreObjectInfo.Id"/>).</param>
/// <param name="Version">The version to lock; it must hold content, not a delete marker.</param>
/// <param name="Name">
/// Displayed file name, for example the module's attachment name; the extension of the object key is appended
/// when the name does not already end with it. <c>null</c> uses the last segment of the object key.
/// </param>
/// <param name="CommentId">
/// Optional comment of the same request; leave <c>null</c> to show the file in the request's attachment panel to
/// every signer.
/// </param>
public sealed record ApprovalAttachmentLink(string RequestId, string Bucket, string ObjectId, int Version,
   string? Name = null, string? CommentId = null);
