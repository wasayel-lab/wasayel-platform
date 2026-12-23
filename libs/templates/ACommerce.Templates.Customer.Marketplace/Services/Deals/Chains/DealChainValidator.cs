using System.Text.RegularExpressions;

namespace ACommerce.Templates.Customer.Marketplace.Services.Deals.Chains;

public static class DealChainValidator
{
    static readonly Regex PartyKeyPattern = new("^[a-z][a-z0-9_]{1,31}$", RegexOptions.Compiled);

    public static string? Validate(
        DealChainSaveRequest request, IReadOnlyCollection<string> activeShippingSlugs)
    {
        if (!DealChainCatalog.IsKnownPattern(request.Pattern))
            return DealChainRefusals.PatternUnknown;

        var definition = DealPatternCatalog.For(request.Pattern);
        var names = request.Stages.Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0) return DealChainRefusals.StageNone;

        var selected = new List<DealStage>();
        foreach (var name in names)
        {
            if (!Enum.TryParse<DealStage>(name, ignoreCase: false, out var stage)
                || !Enum.IsDefined(stage) || !definition.Includes(stage))
                return DealChainRefusals.StageOutsidePattern;
            selected.Add(stage);
        }
        if (!selected.Contains(DealStage.Offered))
            return DealChainRefusals.StageMissingOffered;

        foreach (var (stageName, actor) in request.StageActors)
        {
            if (!Enum.TryParse<DealStage>(stageName, ignoreCase: false, out var stage)
                || !selected.Contains(stage))
                return DealChainRefusals.StageOutsidePattern;
            if (!DealPatternCatalog.Actors.Contains(actor, StringComparer.Ordinal))
                return DealChainRefusals.ActorUnknown;
        }

        if (request.ExtraParties.Count > 5)
            return DealChainRefusals.PartyTooMany;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var party in request.ExtraParties)
        {
            var key = (party.Key ?? "").Trim().ToLowerInvariant();
            if (!PartyKeyPattern.IsMatch(key))
                return DealChainRefusals.PartyKeyInvalid;
            if (DealChainCatalog.CoreParties.Any(p => p.Key == key) || !seen.Add(key))
                return DealChainRefusals.PartyKeyDuplicate;
            if (string.IsNullOrWhiteSpace(party.LabelAr) && string.IsNullOrWhiteSpace(party.LabelEn))
                return DealChainRefusals.PartyLabelMissing;
        }

        var shipping = (request.OperationShippingProvider ?? "").Trim();
        if (shipping.Length > 0
            && !activeShippingSlugs.Contains(shipping, StringComparer.Ordinal))
            return DealChainRefusals.ShippingProviderNotBound;

        return null;
    }
}
