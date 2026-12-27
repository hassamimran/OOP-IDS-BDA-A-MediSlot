namespace MediSlot.Services;

public record CardChargeResult(bool Ok, string Reference, string? Error);

// How MediSlot takes money. Two kinds of payment:
//  * JazzCash / Easypaisa: a payment REQUEST is sent to the patient's app and the patient approves it there
//    (RequestPaymentAsync); the provider later reports the result -> BookingService.ResolvePaymentAsync.
//  * Card: the card is charged straight away (ChargeCardAsync), no app approval.
//
// SimulatedPaymentGateway does NOT contact any provider (IsLive = false). For production, implement this interface with a real
// provider (JazzCash / Easypaisa merchant APIs for wallets; a card gateway such as Safepay, PayFast or Stripe-like services for cards)
// and register it in Program.cs.
//
// PCI WARNING: card number / expiry / CVV must never be stored or logged by MediSlot. In production let the gateway's hosted
// card fields (an iframe / JavaScript component) collect them so they never touch your server at all.
public interface IPaymentGateway
{
    bool IsLive { get; }
    Task<string> RequestPaymentAsync(string method, string mobile, string cnicLast6, int amount, string bookingToken);
    Task<CardChargeResult> ChargeCardAsync(string cardNumber, int expMonth, int expYear, string cvv, int amount, string bookingToken);
}

public class SimulatedPaymentGateway : IPaymentGateway
{
    public bool IsLive => false;

    public Task<string> RequestPaymentAsync(string method, string mobile, string cnicLast6, int amount, string bookingToken)
    {
        var prefix = method == "JazzCash" ? "JC" : "EP";
        return Task.FromResult(prefix + Random.Shared.NextInt64(1_000_000_000L, 9_999_999_999L));
    }

    // demo rule: every valid card is accepted except the well-known "declined" test number 4000 0000 0000 0002
    public Task<CardChargeResult> ChargeCardAsync(string cardNumber, int expMonth, int expYear, string cvv, int amount, string bookingToken)
    {
        if (cardNumber == "4000000000000002") return Task.FromResult(new CardChargeResult(false, "", "Your card was declined. Please try another card."));
        return Task.FromResult(new CardChargeResult(true, "CD" + Random.Shared.NextInt64(1_000_000_000L, 9_999_999_999L), null));
    }
}
