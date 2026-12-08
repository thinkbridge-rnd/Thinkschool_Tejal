namespace OrderRefactoring.Models;

public class CreateOrderRequest
{
    public int custId { get; set; }
    public List<ItemReq> items { get; set; } = new();
    public string coupon { get; set; } = string.Empty;
    public string addr { get; set; } = string.Empty;
}