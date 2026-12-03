namespace Commerce.Infrastructure.Services;

/// <summary>Outcome of a bulk mutation: how many records changed plus per-record failures.</summary>
public sealed record BulkResult(int Affected, IReadOnlyList<string> Errors);
