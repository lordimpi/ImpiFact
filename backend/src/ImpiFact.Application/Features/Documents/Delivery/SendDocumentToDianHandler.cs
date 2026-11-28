using ImpiFact.Application.Abstractions;
using ImpiFact.Application.Abstractions.Companies;
using ImpiFact.Application.Abstractions.Documents;
using ImpiFact.Application.Abstractions.Messaging;
using ImpiFact.Application.Abstractions.Observability;
using ImpiFact.Application.Abstractions.Persistence;
using ImpiFact.Application.Abstractions.Protection;
using ImpiFact.Application.Features.Documents.Issue;
using ImpiFact.Dian.Soap;
using ImpiFact.Domain.Catalog;
using ImpiFact.Domain.Common;
using ImpiFact.Domain.Documents;
using Microsoft.Extensions.Logging;

namespace ImpiFact.Application.Features.Documents.Delivery;

/// <summary>
/// Handler del mensaje <c>SendDocumentToDian</c> en el Worker (Arquitectura detallada, sección 7, pasos 7, 8 y 10):
/// empaqueta el XML firmado en el ZIP (archivo comprimido) con el nombre que exige la DIAN (la autoridad tributaria de
/// Colombia), lo envía y deja el documento en el estado que corresponde a la respuesta.
/// </summary>
/// <remarks>
/// <para>
/// Operación: en producción, SendBillSync; en habilitación (pruebas) con <c>testSetId</c> (el set de pruebas que
/// asigna la DIAN, de la ruta <c>/{testSetId}</c>), SendTestSetAsync; en habilitación sin él, SendBillSync al servicio
/// de habilitación, como ApiDian (la implementación de referencia en PHP).
/// </para>
/// <para>
/// Estados (supuesto C4): si no se alcanzó a enviar, el documento sigue en <c>Queued</c> y el mensaje se reintenta; si
/// la DIAN decidió, <c>Sent</c> y luego <c>Accepted</c>, <c>AcceptedWithWarnings</c> o <c>Rejected</c>; con la regla
/// 90 se consulta GetStatus con el CUFE (código único de la factura electrónica) y se toma esa respuesta; si se envió
/// sin respuesta o «en proceso» (98), <c>Sent</c> → <c>Unconfirmed</c> y se programa <c>PollDianStatus</c>; con la
/// ZipKey del set de pruebas, <c>Sent</c> y se programa GetStatusZip; con un SOAP Fault del que envía,
/// <c>Failed</c> y aviso, salvo que un intento anterior (de esta llamada o de un mensaje anterior) haya podido llegar
/// a la DIAN: entonces cuenta como «sin respuesta». Un documento que ya no está en <c>Queued</c> no se vuelve a
/// enviar: el mensaje repetido no hace nada. Two messages of the same document that run at the same time make one call:
/// before calling, each one claims the document row (<see cref="IDocumentDelivery.Claim"/>) in the short transaction, and
/// the one whose claim fails ends without side effects. A message that starts after another one's claim, while that one
/// still waits for the DIAN (its attempt has no result and its message runs, see
/// <see cref="IDocumentDelivery.SendInFlightElsewhereAsync"/>), calls nothing either: it throws
/// <see cref="DianSendInFlightException"/> and the Worker retries it later.
/// </para>
/// <para>
/// An invoice type 04 (phase 7a, T5) is sent from <c>ContingencyPending</c> with the XML signed when it was issued, through
/// this same path: the DIAN decision leaves it <c>Accepted</c> (with its AttachedDocument, PDF and email) or
/// <c>Rejected</c> (with its notice). While the DIAN does not receive it, it stays pending: a SOAP Fault leaves a notice
/// instead of <c>Failed</c>, and when the attempts run out another one is scheduled (see <see cref="ContingencyDelivery"/>).
/// </para>
/// </remarks>
internal sealed class SendDocumentToDianHandler(
    DianDelivery delivery,
    IDocumentDelivery documents,
    IDocumentStore store,
    IIssuerContextReads issuers,
    ICertificateStore certificates,
    IDianServiceUrls urls,
    INumberingSequences numbering,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    IClock clock,
    ImpiFactMetrics metrics,
    ILogger<SendDocumentToDianHandler> logger) : IOutboxMessageHandler
{
    /// <summary>Espera hasta la primera consulta de un documento enviado sin decisión.</summary>
    public static readonly TimeSpan FirstStatusPoll = TimeSpan.FromMinutes(1);

    public string MessageType => OutboxMessageTypes.SendDocumentToDian;

    public async Task HandleAsync(OutboxMessageContext message, CancellationToken ct)
    {
        var payload = message.GetPayload<SendDocumentToDianPayload>();
        var companyId = message.CompanyId
            ?? throw new PermanentOutboxFailureException($"Outbox message {message.MessageId} has no company.");
        var document = await documents.FindForUpdateAsync(companyId, payload.DocumentId, ct)
            ?? throw new PermanentOutboxFailureException($"Document {payload.DocumentId} does not exist.");
        // An invoice type 04 waits as ContingencyPending and is sent from that status (ContingencyPending → Sent).
        if (document.Status is not (DocumentStatus.Queued or DocumentStatus.ContingencyPending))
        {
            logger.LogInformation("Document {DocumentId} is already {Status}; it is not sent again.", document.Id, document.Status);
            return;
        }

        // Another message claimed the document and has not saved what the DIAN answered (M1 residual): this one calls nothing
        // and is retried; it ends once that send decided the document, sends it if that call did not reach the DIAN, and,
        // if its own attempts run out first, OnFailedAsync hands the possible arrival over to GetStatus.
        if (await documents.SendInFlightElsewhereAsync(companyId, document.Id, message.MessageId, clock.UtcNow, ct))
        {
            throw new DianSendInFlightException(
                $"Document {document.Id} is being sent to the DIAN by another message; outbox message {message.MessageId} is retried later.");
        }

        var kind = DianFileCounters.KindOf(document);
        var signedXml = await store.ReadFileAsync(companyId, document.Id, DocumentFileKind.SignedXml, ct)
            ?? throw new PermanentOutboxFailureException($"Document {document.Id} has no signed XML.");
        var issuer = await issuers.GetAsync(companyId, document.DocumentTypeId, DocumentFamilies.Of(document.DocumentTypeId), ct)
            ?? throw new PermanentOutboxFailureException($"Company {companyId} does not exist.");
        // The version read now is the one the claim below (or the hold) saves over: if another message of the same document
        // saves first, this one sees a newer stored version and ends without side effects.
        var readVersion = document.RowVersion;
        if (!issuer.Company.IsActive)
        {
            await HoldAsync(message, payload, document, readVersion, ct);
            return;
        }

        var secretRef = issuer.Certificate?.SecretRef
            ?? throw new PermanentOutboxFailureException($"Company {companyId} has no active certificate.");

        var testSetId = document.TypeEnvironmentId == TypeEnvironment.Production || string.IsNullOrWhiteSpace(payload.TestSetId)
            ? null
            : payload.TestSetId.Trim();
        var operation = testSetId is null ? DianOperation.SendBillSync : DianOperation.SendTestSetAsync;

        // El certificado y la dirección se resuelven antes de guardar la fila del intento: así una fila sin resultado
        // (finished_at nulo) siempre es una llamada que empezó y que la DIAN pudo haber recibido.
        using var certificate = await certificates.LoadAsync(companyId, secretRef, ct);
        var endpoint = new DianEndpoint(urls.ForEnvironment(document.TypeEnvironmentId), certificate);
        var startedAt = clock.UtcNow;

        // Transacción corta: el documento reclamado (claim), el consecutivo de nombres de archivo y la fila del intento con el
        // ZIP enviado. The claim saves the document row with a new row_version: a second message of the same document running
        // at the same time (end-of-7a verification, M1) fails this save, before calling the DIAN, and ends.
        DianSubmission submission;
        byte[] zip;
        try
        {
            await using var transaction = await unitOfWork.BeginTransactionAsync(ct);
            documents.Claim(document);
            var year = ColombiaTime.Today(startedAt).Year;
            var counter = await DianFileCounters.TakeAsync(numbering, unitOfWork, companyId, DianFileNames.Prefix(kind), year, ct);
            var entry = DianFileNames.XmlEntry(kind, issuer.Company.IdentificationNumber, year, counter);
            zip = DianZip.Create(entry, signedXml, ColombiaTime.Local(startedAt));
            submission = await delivery.BeginAsync(document, operation, zipKey: null, zip, ct);
            await transaction.CommitAsync(ct);
        }
        catch (PersistenceConflictException) when (!ct.IsCancellationRequested)
        {
            if (await ClaimedElsewhereAsync(document, readVersion, ct))
            {
                logger.LogInformation(
                    "Document {DocumentId} was claimed by another send message at the same time; outbox message {MessageId} sends nothing.",
                    document.Id, message.MessageId);
                return;
            }

            // Another conflict, such as two first sends of the year creating the file counter at once: the message retries.
            throw;
        }

        var fileName = DianFileNames.SoapFileName(document.Prefix, document.Number);
        var content = Convert.ToBase64String(zip);
        DianSoapRequest request = testSetId is null
            ? new SendBillSyncRequest(fileName, content)
            : new SendTestSetAsyncRequest(fileName, content, testSetId);

        var answer = await delivery.CallAsync(submission, request, endpoint, ct);
        if (answer is DianAnswer.AlreadyProcessed)
        {
            answer = await delivery.ReconcileAsync(document, endpoint, ct);
        }

        if (answer is DianAnswer.Refused refused
            && await documents.FirstPossibleArrivalAsync(companyId, document.Id, submission.Id, ct) is not null)
        {
            // Un intento anterior pudo llegar a la DIAN (por ejemplo, su respuesta no se alcanzó a guardar): el SOAP
            // Fault puede ser la DIAN rechazando una repetición, no el documento. Se consulta su estado.
            answer = new DianAnswer.NoAnswer($"An earlier attempt may have reached the DIAN; this one was refused: {refused.Reason}");
        }

        if (answer is DianAnswer.NotDelivered notDelivered)
        {
            // Se guarda el intento con su resultado; el documento sigue en Queued (o ContingencyPending) y el Worker reintenta
            // el mensaje.
            await unitOfWork.SaveChangesAsync(ct);
            throw new DianNotDeliveredException($"The DIAN did not receive document {document.Id}: {notDelivered.Reason}");
        }

        await ApplyAsync(document, answer, startedAt, endpoint, ct);
        await unitOfWork.SaveChangesAsync(ct);

        // Después de guardar: un guardado que falla (por ejemplo, otro proceso ya lo cambió) no cuenta.
        metrics.DocumentIssued(document);
        metrics.DocumentDecided(document);
    }

    /// <summary>
    /// El Worker se rindió con el mensaje (por ejemplo, la DIAN no estuvo disponible en ninguno de los intentos) y el
    /// documento sigue en <c>Queued</c>. Si algún intento guardado pudo llegar a la DIAN (ver
    /// <see cref="IDocumentDelivery.FirstPossibleArrivalAsync"/>), el documento pasa a <c>Sent</c> → <c>Unconfirmed</c>
    /// y se programa <c>PollDianStatus</c> con GetStatus y el CUFE, porque la DIAN pudo haberlo aceptado; solo si
    /// ninguno pudo llegar pasa a <c>Failed</c>. El aviso de la tarea fallida lo deja el Worker.
    /// </summary>
    /// <remarks>
    /// El Worker lo llama antes de guardar el fallo del mensaje y puede llamarlo otra vez si el proceso se cae en medio:
    /// un documento que ya no está en <c>Queued</c> no se toca.
    /// </remarks>
    public async Task OnFailedAsync(OutboxMessageContext message, CancellationToken ct)
    {
        var payload = message.GetPayload<SendDocumentToDianPayload>();
        if (message.CompanyId is not { } companyId
            || await documents.FindForUpdateAsync(companyId, payload.DocumentId, ct) is not
                { Status: DocumentStatus.Queued or DocumentStatus.ContingencyPending } document)
        {
            return;
        }

        if (await documents.FirstPossibleArrivalAsync(companyId, document.Id, exceptSubmissionId: null, ct) is { } sentAt)
        {
            document.MoveTo(DocumentStatus.Sent);
            document.SentAt = sentAt;
            document.MoveTo(DocumentStatus.Unconfirmed);
            await delivery.SchedulePollAsync(document, DianStatusQuery.GetStatus, clock.UtcNow + FirstStatusPoll, ct);
            await unitOfWork.SaveChangesAsync(ct);
            logger.LogWarning(
                "Document {DocumentId} could not be sent to the DIAN after every attempt, but an attempt may have reached it; it is marked Unconfirmed and its status will be polled.",
                document.Id);
            return;
        }

        if (document.Status == DocumentStatus.ContingencyPending)
        {
            await KeepContingencyPendingAsync(document, payload, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return;
        }

        document.MoveTo(DocumentStatus.Failed);
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogWarning("Document {DocumentId} could not be sent to the DIAN after every attempt; it is marked Failed.", document.Id);
    }

    /// <summary>
    /// The company is inactive: the document keeps its status and one message waits for the next look (see
    /// <see cref="InactiveCompanyHold"/>). A repeated message of the same document (end-of-7a verification, M1) does not
    /// carry on: when another one already waits it simply ends, and when two are held at the same time the claim lets only
    /// one of them schedule the next look.
    /// </summary>
    private async Task HoldAsync(OutboxMessageContext message, SendDocumentToDianPayload payload, Document document, long readVersion, CancellationToken ct)
    {
        var others = (await documents.LiveSendsAsync(document.CompanyId, [document.Id], ct))
            .Where(send => send.MessageId != message.MessageId)
            .ToList();
        if (others.Any(send => !send.Running))
        {
            logger.LogInformation(
                "Company {CompanyId} is inactive and document {DocumentId} already has another send waiting; outbox message {MessageId} ends.",
                document.CompanyId, document.Id, message.MessageId);
            return;
        }

        documents.Claim(document);
        try
        {
            await InactiveCompanyHold.HoldAsync(message, payload, document.CompanyId, outbox, unitOfWork, clock, logger, ct);
        }
        catch (PersistenceConflictException) when (!ct.IsCancellationRequested)
        {
            if (await ClaimedElsewhereAsync(document, readVersion, ct))
            {
                logger.LogInformation(
                    "Document {DocumentId} was held or sent by another message at the same time; outbox message {MessageId} ends.",
                    document.Id, message.MessageId);
                return;
            }

            throw;
        }
    }

    /// <summary>Whether another message saved the document after this one read it (the stored version is not the one read).</summary>
    private async Task<bool> ClaimedElsewhereAsync(Document document, long readVersion, CancellationToken ct) =>
        await documents.StoredRowVersionAsync(document.CompanyId, document.Id, ct) != readVersion;

    /// <summary>
    /// No attempt of an invoice type 04 reached the DIAN: it stays <c>ContingencyPending</c> (never <c>Failed</c>: it was
    /// issued and must still be transmitted, annex 1.9, 12.2) and, within <see cref="ContingencyDelivery.AutomaticWindow"/>
    /// of being stored, another attempt is scheduled after <see cref="ContingencyDelivery.RetryInterval"/>; after that the
    /// company gets a notice and only <c>send-pending</c> sends it.
    /// </summary>
    private async Task KeepContingencyPendingAsync(Document document, SendDocumentToDianPayload payload, CancellationToken ct)
    {
        var now = clock.UtcNow;
        if (now >= document.CreatedAt + ContingencyDelivery.AutomaticWindow)
        {
            delivery.NotifyContingencyStillPending(document);
            return;
        }

        await outbox.EnqueueAsync(OutboxMessageTypes.SendDocumentToDian, payload, document.CompanyId, now + ContingencyDelivery.RetryInterval, ct);
        logger.LogWarning(
            "Contingency invoice {DocumentId} did not reach the DIAN after every attempt; it stays pending and is sent again in {Interval}.",
            document.Id, ContingencyDelivery.RetryInterval);
    }

    private async Task ApplyAsync(Document document, DianAnswer answer, DateTimeOffset startedAt, DianEndpoint endpoint, CancellationToken ct)
    {
        if (answer is DianAnswer.Refused refused)
        {
            if (document.Status == DocumentStatus.ContingencyPending)
            {
                delivery.RefuseContingency(document, refused.Reason);
            }
            else
            {
                delivery.Refuse(document, refused.Reason);
            }

            return;
        }

        document.MoveTo(DocumentStatus.Sent);
        document.SentAt = startedAt;
        switch (answer)
        {
            case DianAnswer.Decided decided:
                await delivery.DecideAsync(document, decided, endpoint, ct);
                break;
            case DianAnswer.ZipReceived received:
                document.TrackId = received.ZipKey;
                await delivery.SchedulePollAsync(document, DianStatusQuery.GetStatusZip, clock.UtcNow + DianPollSchedule.FirstZipPoll, ct);
                break;
            default:
                // Sin respuesta, «en proceso» (98) o un resultado que no decide: se consulta después con el CUFE.
                DianDelivery.Stamp(document, (answer as DianAnswer.InProcess)?.Result);
                document.MoveTo(DocumentStatus.Unconfirmed);
                await delivery.SchedulePollAsync(document, DianStatusQuery.GetStatus, clock.UtcNow + FirstStatusPoll, ct);
                break;
        }
    }

}

/// <summary>
/// The consecutives of the DIAN file names of a company (supuesto C2; annex 1.9, sections 6.7 and 6.8): one per XML prefix
/// (<c>fv</c>, <c>nc</c>, <c>nd</c>, <c>dse</c>, <c>nds</c>) and one for the ZIP packages (<c>z</c>), each restarting every
/// year. A single send and a batch take them through here, so they never repeat a name.
/// </summary>
internal static class DianFileCounters
{
    /// <summary>Prefix of the counter of the ZIP packages sent in a batch (annex 1.9, section 6.8).</summary>
    public const string ZipPrefix = "z";

    /// <summary>
    /// Siguiente número del consecutivo de nombres de archivo de la empresa para ese prefijo y año (supuesto C2). El
    /// primer envío del año crea el consecutivo en 1; si dos envíos lo crean a la vez, uno choca con el índice único y
    /// su mensaje se reintenta.
    /// </summary>
    public static async Task<long> TakeAsync(
        INumberingSequences numbering, IUnitOfWork unitOfWork, Guid companyId, string filePrefix, int year, CancellationToken ct)
    {
        var scopeKey = NumberingScope.ForDianFile(filePrefix, year);
        if (await numbering.TakeNextAsync(companyId, scopeKey, ct) is { } taken)
        {
            return taken;
        }

        await numbering.OpenAsync(companyId, scopeKey, firstNumber: 1, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await numbering.TakeNextAsync(companyId, scopeKey, ct)
            ?? throw new InvalidOperationException($"The file name sequence {scopeKey} was not created.");
    }

    public static DianFileKind KindOf(Document document) => document.DocumentTypeId switch
    {
        // Factura de venta nacional, de exportación y de contingencia (tipos 03 y 04).
        1 or 2 or DocumentFamilies.ContingencyInvoiceType or DocumentFamilies.DianContingencyInvoiceType => DianFileKind.Invoice,
        4 => DianFileKind.CreditNote,
        5 => DianFileKind.DebitNote,
        DocumentFamilies.SupportDocumentType => DianFileKind.SupportDocument,
        DocumentFamilies.SupportDocumentAdjustmentNoteType => DianFileKind.SupportDocumentAdjustmentNote,
        _ => throw new PermanentOutboxFailureException(
            $"Document {document.Id} has type {document.DocumentTypeId}, which is not sent to the DIAN yet."),
    };
}
