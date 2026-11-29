using ImpiFact.Application.Abstractions.Auditing;

namespace ImpiFact.Application.Tests.Auditing;

/// <summary>Keeps what a use case records, apart from what it records detached.</summary>
public sealed class FakeAuditTrail : IAuditTrail
{
    public List<AuditEntry> Recorded { get; } = [];

    public List<AuditEntry> Detached { get; } = [];

    public void Record(AuditEntry entry) => Recorded.Add(entry);

    public void RecordDetached(AuditEntry entry) => Detached.Add(entry);
}
