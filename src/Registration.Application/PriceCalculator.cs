namespace Registration.Application;

/// <summary>
/// Totals from the per-service results of pGetRegistrationServiceDetails. Per-line nets come from the
/// procedure; this only sums them. UNVERIFIED against the legacy browser totals (docs/registration-contract.md,
/// pricing section): quantity above 1, bill-level discount and cash round-off are not supported yet.
/// </summary>
public static class PriceCalculator
{
    public static PricedOrder Totals(IReadOnlyList<PricedLine> lines)
    {
        var gross = lines.Sum(l => l.Amount);
        var net = lines.Sum(l => l.Net);
        return new PricedOrder(lines, gross, gross - net, RoundOff: 0m, net);
    }
}
