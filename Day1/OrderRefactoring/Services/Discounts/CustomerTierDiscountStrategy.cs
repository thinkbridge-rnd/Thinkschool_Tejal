namespace OrderRefactoring.Services.Discounts;

public class CustomerTierDiscountStrategy : IDiscountStrategy
{
    public decimal Calculate(DiscountContext context)
    {
        return context.Customer.Tier.ToUpperInvariant() switch
        {
            "GOLD" => context.SubTotal * 0.10m,
            "SILVER" => context.SubTotal * 0.05m,
            "BRONZE" => context.SubTotal * 0.02m,
            _ => 0m
        };
    }
}
