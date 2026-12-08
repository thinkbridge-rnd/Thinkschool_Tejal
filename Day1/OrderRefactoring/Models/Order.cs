namespace OrderRefactoring.Models;

public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public DateTime OrderDate { get; set; }
    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal Shipping { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;

      public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
}