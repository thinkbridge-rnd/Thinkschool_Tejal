namespace OrderRefactoring.Models;

public class CreateOrderResponse
{
    public int OrderId { get; set; }
    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal Shipping { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = string.Empty;
}