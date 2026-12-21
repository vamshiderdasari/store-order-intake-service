using Core.Capacity;
using Core.Configuration;
using Core.Time;
using Core.Validation;

namespace Core.Decisions;

public sealed class OrderDecisionEngine
{
    public const string NoOrderCapacity = "NO_ORDER_CAPACITY";
    public const string NoItemCapacity = "NO_ITEM_CAPACITY";
    public const string CarrierUnavailable = "CARRIER_UNAVAILABLE";
    public const string PastCutoff = "PAST_CUTOFF";
    public const string StoreShutOff = "STORE_SHUT_OFF";
    public const string InvalidMessage = "INVALID_MESSAGE";

    private readonly CapacityConfiguration _configuration;
    private readonly CutoffCalculator _cutoffCalculator;

    public OrderDecisionEngine(
        CapacityConfiguration configuration,
        CutoffCalculator? cutoffCalculator = null)
    {
        _configuration = configuration;
        _cutoffCalculator = cutoffCalculator ?? new CutoffCalculator();
    }

    public OrderDecision Evaluate(
        OrderMessage message,
        int committedOrders,
        int committedItems)
    {
        var reasons = new List<string>();
        var payload = message.Payload;
        var store = _configuration.Stores.FirstOrDefault(candidate =>
            string.Equals(candidate.StoreId, payload.StoreId, StringComparison.Ordinal));
        var carrier = _configuration.Carriers.FirstOrDefault(candidate =>
            string.Equals(candidate.CarrierCode, payload.Carrier, StringComparison.Ordinal));

        if (store is null)
        {
            reasons.Add(InvalidMessage);
            return new OrderDecision(false, reasons, Array.Empty<string>());
        }

        var resolution = CapacityResolver.Resolve(
            _configuration,
            payload.StoreId,
            payload.ShipDate);

        if (resolution is not null && resolution.Source == "shut-off")
        {
            // Capacity is zero and explicit shut-off reason supersedes carrier/cutoff checks.
            return new OrderDecision(false, new[] { StoreShutOff }, Array.Empty<string>());
        }
        else if (resolution is not null)
        {
            if (committedOrders + 1 > resolution.MaxOrders)
            {
                reasons.Add(NoOrderCapacity);
            }

            var itemCount = payload.Items.Sum(item => item.Qty);
            if (committedItems + itemCount > resolution.MaxItems)
            {
                reasons.Add(NoItemCapacity);
            }
        }
        else
        {
            reasons.Add(InvalidMessage);
        }

        if (carrier is not null)
        {
            var assigned = store.Carriers.Any(code =>
                string.Equals(code, carrier.CarrierCode, StringComparison.Ordinal));
            var blackedOut = carrier.BlackoutDates.Contains(payload.ShipDate);

            if (!assigned || blackedOut)
            {
                reasons.Add(CarrierUnavailable);
            }
            else
            {
                var cutoff = _cutoffCalculator.CalculateCutoff(
                    store,
                    carrier,
                    payload.ShipDate);
                if (_cutoffCalculator.IsPastCutoff(message.SentAt, cutoff))
                {
                    reasons.Add(PastCutoff);
                }
            }
        }
        else
        {
            reasons.Add(InvalidMessage);
        }

        return new OrderDecision(reasons.Count == 0, reasons, Array.Empty<string>());
    }
}
