namespace OrderRefactoring.Services.Discounts;

/// <summary>
/// A single discount rule. Returns the discount amount for its own rule;
/// OrderService sums all strategies and applies the overall 40% cap.
/// </summary>
public interface IDiscountStrategy
{
    decimal Calculate(DiscountContext context);
}
