using ImpiFact.Application.Abstractions.Email;
using ImpiFact.Infrastructure.Email;
using MimeKit;

namespace ImpiFact.Integration.Tests.Features.Documents.Email;

/// <summary>
/// The MIME message that <see cref="MailKitEmailSender"/> builds: an attachment with a content id travels as an inline
/// linked resource (<c>multipart/related</c>) the HTML can reference with <c>cid:</c>, and the rest stay ordinary
/// attachments. Needs no SMTP server.
/// </summary>
public sealed class MailKitMimeTests
{
    private static readonly MailServer Server = new("smtp.test", 25, null, null, MailEncryption.None, "no-reply@impifact.test", "ImpiFact");

    [Test]
    public void An_attachment_with_a_content_id_becomes_an_inline_linked_resource()
    {
        byte[] logo = [0x89, 0x50, 0x4E, 0x47];
        byte[] zip = [0x50, 0x4B, 0x03, 0x04];
        var message = Message(
            "<img src=\"cid:company-logo@impifact\">",
            new EmailAttachment("ad1.zip", "application/zip", zip),
            new EmailAttachment("logo.png", "image/png", logo, ContentId: "company-logo@impifact"));

        using var mime = MailKitEmailSender.Build(Server, message);

        var related = mime.BodyParts.OfType<MimePart>().Single(part => part.ContentType.MimeType == "image/png");
        var attachment = mime.Attachments.OfType<MimePart>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(related.ContentId, Is.EqualTo("company-logo@impifact"));
            Assert.That(related.IsAttachment, Is.False, "The logo is inline, not a file to download.");
            Assert.That(Bytes(related), Is.EqualTo(logo));
            Assert.That(mime.Body?.ContentType.MimeType, Is.EqualTo("multipart/mixed"));
            Assert.That(Entities(mime).OfType<MultipartRelated>(), Has.Exactly(1).Items);
            Assert.That(attachment.FileName, Is.EqualTo("ad1.zip"));
            Assert.That(attachment.ContentId, Is.Null);
            Assert.That(Bytes(attachment), Is.EqualTo(zip));
            Assert.That(mime.HtmlBody, Is.EqualTo("<img src=\"cid:company-logo@impifact\">"));
        });
    }

    [Test]
    public void Attachments_without_a_content_id_stay_ordinary_attachments()
    {
        using var mime = MailKitEmailSender.Build(Server, Message("<p>Hola</p>", new EmailAttachment("ad1.zip", "application/zip", [1, 2, 3])));

        Assert.Multiple(() =>
        {
            Assert.That(mime.Attachments.OfType<MimePart>().Select(part => part.FileName), Is.EqualTo(new[] { "ad1.zip" }));
            Assert.That(Entities(mime).OfType<MultipartRelated>(), Is.Empty);
            Assert.That(mime.HtmlBody, Is.EqualTo("<p>Hola</p>"));
            Assert.That(mime.TextBody, Is.EqualTo("Hola"));
        });
    }

    [Test]
    public void A_message_without_attachments_keeps_its_html_and_text_alternatives()
    {
        using var mime = MailKitEmailSender.Build(Server, Message("<p>Hola</p>"));

        Assert.Multiple(() =>
        {
            Assert.That(mime.Body?.ContentType.MimeType, Is.EqualTo("multipart/alternative"));
            Assert.That(mime.Attachments, Is.Empty);
            Assert.That(mime.Subject, Is.EqualTo("Asunto"));
            Assert.That(mime.To.Mailboxes.Select(mailbox => mailbox.Address), Is.EqualTo(new[] { "buyer@example.com" }));
        });
    }

    private static EmailMessage Message(string html, params EmailAttachment[] attachments) =>
        new(["buyer@example.com"], [], "Asunto", html, "Hola", attachments);

    /// <summary>Every entity of the MIME tree, multiparts included (<see cref="MimeMessage.BodyParts"/> yields only the leaves).</summary>
    private static List<MimeEntity> Entities(MimeMessage mime)
    {
        var entities = new List<MimeEntity>();
        using var iterator = new MimeIterator(mime);
        while (iterator.MoveNext())
        {
            entities.Add(iterator.Current);
        }

        return entities;
    }

    private static byte[] Bytes(MimePart part)
    {
        using var buffer = new MemoryStream();
        part.Content!.DecodeTo(buffer);
        return buffer.ToArray();
    }
}
