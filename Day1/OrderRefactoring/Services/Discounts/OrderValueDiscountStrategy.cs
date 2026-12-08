namespace OrderRefactoring.Services.Discounts;

public class OrderValueDiscountStrategy : IDiscountStrategy
{
    public decimal Calculate(DiscountContext context)
    {
        if (context.SubTotal > 1000)
            return context.SubTotal * 0.03m;

        if (context.SubTotal > 500)
            return context.SubTotal * 0.01m;

        return 0m;
    }
}
