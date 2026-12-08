namespace OrderRefactoring.Services.Discounts;

public class CategoryDiscountStrategy : IDiscountStrategy
{
    public decimal Calculate(DiscountContext context)
    {
        decimal discount = 0m;

        foreach (var item in context.Items)
        {
            var category = context.Products[item.ProductId].Category;

            if (context.CategoryCounts[category] > 50)
                discount += item.LineTotal * 0.005m;
        }

        return discount;
    }
}
