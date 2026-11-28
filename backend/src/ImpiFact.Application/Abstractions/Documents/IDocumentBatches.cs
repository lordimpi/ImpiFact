using ImpiFact.Domain.Documents;

namespace ImpiFact.Application.Abstractions.Documents;

/// <summary>
/// Batches of documents (<c>document_batches</c>; phase 7a, T8) and their files. Every query puts the company in the WHERE,
/// so a batch of another company answers like a missing one. Rows are added to the unit of work of the request or of the
/// Worker message; the caller saves. The batch carries a row version: two changes of the same batch at the same time (two
/// sends, or a send and an addition) cannot both be saved.
/// </summary>
public interface IDocumentBatches
{
    /// <summary>The company's batch, tracked for changes; null if it does not exist in that company.</summary>
    Task<DocumentBatch?> FindAsync(Guid companyId, Guid id, CancellationToken ct);

    /// <summary>The company's batch with that name (unique per company), tracked; null if there is none.</summary>
    Task<DocumentBatch?> FindByNameAsync(Guid companyId, string name, CancellationToken ct);

    void Add(DocumentBatch batch);

    /// <summary>
    /// Claims a tracked batch for an addition, inside the transaction of the request: saves its row at once with a new
    /// <c>row_version</c> and nothing else, so the row stays locked for this request until it ends. When another request
    /// changed the batch after it was read (another addition, or a send), the claim reads the batch again and retries a
    /// bounded number of times: one per document a batch can take and one more, so additions racing each other (at most
    /// <see cref="DocumentBatch.MaxDocuments"/> of them can be saved) never run out of attempts. Afterwards the batch holds
    /// the values stored now, and the caller checks again whether it can take the document. Additions to one batch then
    /// wait for each other instead of failing (end-of-7a verification: six additions at once gave five 409), while a send
    /// saved meanwhile still wins.
    /// </summary>
    /// <remarks>
    /// Call it before anything else is added to the unit of work: the claim saves what is pending in it, and the numbering,
    /// the document and its files come after it, once (a retried claim never numbers or signs again).
    /// </remarks>
    /// <returns>False when every attempt met another change.</returns>
    Task<bool> ClaimAsync(DocumentBatch batch, CancellationToken ct);

    /// <summary>A page of the company's batches, newest first, without tracking.</summary>
    Task<IReadOnlyList<DocumentBatch>> ListAsync(Guid companyId, int skip, int take, CancellationToken ct);

    Task<long> CountAsync(Guid companyId, CancellationToken ct);

    /// <summary>The documents of the company's batch, tracked, in the order they were added.</summary>
    Task<IReadOnlyList<Document>> DocumentsAsync(Guid companyId, Guid batchId, CancellationToken ct);

    /// <summary>
    /// The DIAN messages of each document of the batch: those of its last answered attempt with messages, by document id.
    /// Documents without messages are missing from the dictionary.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> LastMessagesAsync(Guid companyId, IReadOnlyCollection<Guid> documentIds, CancellationToken ct);

    /// <summary>
    /// Stores a file of the batch under a key generated here (<c>{company}/batches/{batch}/{new id}{extension}</c>), never one
    /// that comes from a request, and returns the key.
    /// </summary>
    Task<string> PutFileAsync(Guid companyId, Guid batchId, byte[] content, string contentType, string extension, CancellationToken ct);
}
