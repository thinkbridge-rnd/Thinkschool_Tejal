using OrderRefactoring.Exceptions;

namespace OrderRefactoring.Services.Discounts;

public class CouponDiscountStrategy : IDiscountStrategy
{
    public decimal Calculate(DiscountContext context)
    {
        var coupon = context.Coupon?.Trim().ToUpperInvariant() ?? "";

        if (coupon == "SAVE10")
            return context.SubTotal * 0.10m;

        if (coupon == "FLAT50")
            return 50m;

        if (coupon.StartsWith("VIP"))
        {
            if (!int.TryParse(coupon.Substring(3), out var percentage)
                || percentage < 0 || percentage > 100)
            {
                throw new OrderValidationException(
                    new Dictionary<string, string[]>
                    {
                        ["coupon"] = ["Invalid VIP coupon."]
                    });
            }

            return context.SubTotal * percentage / 100m;
        }

        return 0m;
    }
}
