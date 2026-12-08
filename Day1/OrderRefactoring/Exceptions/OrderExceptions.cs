namespace OrderRefactoring.Exceptions;

public class CustomerNotFoundException : Exception
{
    public CustomerNotFoundException()
        : base("Customer not found.")
    {
    }
}

public class CustomerBlockedException : Exception
{
    public CustomerBlockedException()
        : base("This customer is blocked.")
    {
    }
}

public class OrderValidationException : Exception
{
    public IDictionary<string, string[]> Errors { get; }

    public OrderValidationException(
        IDictionary<string, string[]> errors)
        : base("Order validation failed.")
    {
        Errors = errors;
    }
}