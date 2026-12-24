using ACommerce.Templates.Customer.Marketplace.Services.Scopes;
using Microsoft.Extensions.Logging;

namespace ACommerce.Templates.Customer.Marketplace.Services;

public sealed class ScopeShadowRecorder : IScopeShadowSink
{
    private readonly ILogger<ScopeShadowRecorder> _logger;
    private long _total;
    private long _mismatches;

    public ScopeShadowRecorder(ILogger<ScopeShadowRecorder> logger) => _logger = logger;

    public long Total => Interlocked.Read(ref _total);
    public long Mismatches => Interlocked.Read(ref _mismatches);

    public void Record(ScopeShadowRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Interlocked.Increment(ref _total);
        if (record.Agrees) return;

        Interlocked.Increment(ref _mismatches);
        _logger.LogWarning(
            "scope shadow mismatch {UseCase} mode={Mode} verdict={Verdict} legacyAllowed={LegacyAllowed} scopedAllowed={ScopedAllowed} legacyScope={LegacyScope} scopedScope={ScopedScope} refusal={Refusal}",
            record.UseCaseId, record.Mode, record.Verdict,
            record.LegacyAllowed, record.ScopedAllowed,
            record.LegacyScopeKey, record.ScopedScopeKey, record.ScopedRefusal);
    }
}
